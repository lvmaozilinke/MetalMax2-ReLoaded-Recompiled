#!/usr/bin/env python3
"""Generate the static decrypted overlay-0 image (recomp/ov0_full.bin) from the ROM.

Usage:
    python tools/build_ov0_full.py <rom-or-prepared.nds> <output_ov0_full.bin>

The input may be either the original ROM or the RomPrep output
(build/mm2r_for_recomp.nds). Compressed overlays are decompressed automatically.

Requires:
    pip install unicorn
"""

from __future__ import annotations

import struct
import sys
from pathlib import Path

try:
    from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_BLOCK
    from unicorn.arm_const import UC_ARM_REG_LR, UC_ARM_REG_R0, UC_ARM_REG_SP
except ImportError:  # pragma: no cover - handled for end users
    raise SystemExit(
        "The Python package 'unicorn' is required.\n"
        "Install it with: py -3.11 -m pip install unicorn"
    )

# Overlay 0 load address and size in the matching MM2R ROM.
OV0_BASE = 0x02274CC0
OV0_SIZE = 0x2980

# Decryption metadata inside overlay 0 (offsets relative to OV0_BASE).
KEY0_OFFSET = 0x1704  # 0x022763C4
IP_OFFSET = 0x1708  # 0x022763C8
DECRYPT_STUBS = (
    (0x022775A4, 0x022775B0),
    (0x022765E0, 0x022765EC),
    (0x02275478, 0x02275484),
    (0x022759B8, 0x022759C4),
    (0x022762CC, 0x022762D8),
)

# Trampolines whose encrypted/compressed target blocks are rebuilt by emulation.
TRAMPOLINES = (
    0x02275258,
    0x022752E0,
    0x02275368,
    0x022753F0,
    0x02276084,
    0x0227610C,
    0x02276194,
    0x0227621C,
    0x02277384,
    0x0227740C,
    0x02277494,
    0x0227751C,
)
TRAMPOLINE_DISPATCH = 0x0219112C
TRAMPOLINE_DISPATCH_VALUE = 0x02278000
TRAMPOLINE_RETURN_LR = 0x0203F914
TRAMPOLINE_TARGET_BIAS = 0x3200
TRAMPOLINE_SIZE_BIAS = 0x0227A84C


def blz_decompress(comp: bytes) -> bytes:
    """Decompress a Nintendo DS BLZ-compressed overlay (same logic as RomPrep)."""
    header = struct.unpack_from("<I", comp, len(comp) - 8)[0]
    decoded_len = struct.unpack_from("<i", comp, len(comp) - 4)[0]
    comp_len = header & 0x00FFFFFF
    extra = (header >> 24) & 0xFF
    prefix = len(comp) - comp_len
    if prefix < 0 or decoded_len < 0 or comp_len <= 0:
        raise ValueError("invalid BLZ overlay header")
    out = bytearray(prefix + comp_len + decoded_len)
    out[:prefix] = comp[:prefix]
    out_span = memoryview(out)[prefix:]
    read = len(comp) - extra
    write = len(out_span)
    while read > prefix:
        read -= 1
        flags = comp[read]
        for _ in range(8):
            if flags & 0x80:
                read -= 1
                a = comp[read]
                read -= 1
                b = comp[read]
                dist = (((a << 8) | b) & 0xFFF) + 3
                length = (a >> 4) + 3
                for _ in range(length):
                    write -= 1
                    out_span[write] = out_span[write + dist]
            else:
                read -= 1
                write -= 1
                out_span[write] = comp[read]
            flags = (flags << 1) & 0xFF
            if read <= prefix:
                break
    if write != 0:
        raise ValueError(f"BLZ decompression failed (write={write})")
    return bytes(out)


def extract_overlay0(rom: bytes) -> bytes:
    fat_off = struct.unpack_from("<I", rom, 0x48)[0]
    ovt_off = struct.unpack_from("<I", rom, 0x50)[0]
    overlay_id, ram_addr, ram_size, _bss_size, _sinit, _send, file_id, _flags = (
        struct.unpack_from("<8I", rom, ovt_off)
    )
    if overlay_id != 0:
        raise ValueError(f"unexpected first overlay id {overlay_id}")
    if ram_addr != OV0_BASE or ram_size != OV0_SIZE:
        raise ValueError(
            "this ROM does not match the supported MM2R version "
            f"(ov0 load=0x{ram_addr:08X} size=0x{ram_size:X}, "
            f"expected load=0x{OV0_BASE:08X} size=0x{OV0_SIZE:X})"
        )
    file_start, file_end = struct.unpack_from("<2I", rom, fat_off + file_id * 8)
    raw = rom[file_start:file_end]
    if len(raw) == ram_size:
        return raw
    if len(raw) < ram_size:
        out = blz_decompress(raw)
        if len(out) != ram_size:
            raise ValueError(
                f"decompressed overlay 0 size mismatch: expected 0x{ram_size:X}, got 0x{len(out):X}"
            )
        return out
    raise ValueError(
        f"unexpected overlay 0 file size 0x{len(raw):X} (expected 0x{ram_size:X})"
    )


def decrypt_overlay0(image: bytes) -> bytearray:
    data = bytearray(image)

    def u32(addr: int) -> int:
        return struct.unpack_from("<I", data, addr - OV0_BASE)[0]

    def w32(addr: int, value: int) -> None:
        struct.pack_into("<I", data, addr - OV0_BASE, value & 0xFFFFFFFF)

    key0 = u32(OV0_BASE + KEY0_OFFSET)
    ip = u32(OV0_BASE + IP_OFFSET)

    for _stub, table in DECRYPT_STUBS:
        r0 = table
        while True:
            addr = u32(r0)
            end_marker = u32(r0 + 4)
            if addr == 0:
                break
            start = (addr - TRAMPOLINE_TARGET_BIAS) & 0xFFFFFFFF
            count = ((end_marker - ip - TRAMPOLINE_TARGET_BIAS) >> 2) & 0x3FFFFFFF
            end = start + count * 4
            r6 = key0
            for pos in range(start, end, 4):
                word = u32(pos)
                r3 = (word ^ r6) & 0xFFFFFFFF
                r1 = (r3 - (r3 >> 8)) & 0xFFFFFFFF
                w32(pos, r3)
                r6 = (r6 ^ r1) & 0xFFFFFFFF
            w32(r0, 0)
            w32(r0 + 4, 0)
            r0 += 8
        for pos in range(table - 12, table, 4):
            w32(pos, 0)

    return data


def rebuild_blocks(image: bytearray) -> None:
    def u32(addr: int) -> int:
        return struct.unpack_from("<I", image, addr - OV0_BASE)[0]

    for trampoline in TRAMPOLINES:
        global_data = trampoline + 0x70
        w2 = struct.unpack_from("<I", image, global_data - OV0_BASE + 8)[0]
        w3 = struct.unpack_from("<I", image, global_data - OV0_BASE + 12)[0]
        target = (w2 - TRAMPOLINE_TARGET_BIAS) & 0xFFFFFFFF
        size = (w3 - TRAMPOLINE_SIZE_BIAS) & 0xFFFFFFFF
        if not (OV0_BASE <= target < OV0_BASE + OV0_SIZE) or size <= 0 or target - OV0_BASE + size > OV0_SIZE:
            raise ValueError(
                f"bad trampoline target 0x{target:08X} size 0x{size:X} for 0x{trampoline:08X}"
            )

        mu = Uc(UC_ARCH_ARM, UC_MODE_ARM)
        mu.mem_map(0x02000000, 0x01100000)
        mu.mem_write(OV0_BASE, bytes(image))
        mu.reg_write(UC_ARM_REG_SP, 0x0300F000)
        mu.reg_write(UC_ARM_REG_LR, TRAMPOLINE_RETURN_LR)
        mu.reg_write(UC_ARM_REG_R0, TRAMPOLINE_DISPATCH)
        mu.mem_write(TRAMPOLINE_DISPATCH, struct.pack("<I", TRAMPOLINE_DISPATCH_VALUE))
        done = [False]

        def on_block(_mu, address, _size, _user_data, _target=target, _done=done):
            if address == _target:
                _done[0] = True
                _mu.emu_stop()

        mu.hook_add(UC_HOOK_BLOCK, on_block)
        try:
            mu.emu_start(trampoline, 0, count=5_000_000)
        except Exception as exc:  # noqa: BLE001 - report unicorn failures clearly
            raise ValueError(
                f"emulation failed for trampoline 0x{trampoline:08X}: {exc}"
            ) from exc
        if not done[0]:
            raise ValueError(f"trampoline 0x{trampoline:08X} did not reach 0x{target:08X}")
        blob = bytes(mu.mem_read(target, size))
        image[target - OV0_BASE : target - OV0_BASE + size] = blob


def build_ov0_full(rom_path: Path) -> bytes:
    rom = rom_path.read_bytes()
    raw_ov0 = extract_overlay0(rom)
    decrypted = decrypt_overlay0(raw_ov0)
    rebuild_blocks(decrypted)
    return bytes(decrypted)


def main(argv: list[str]) -> int:
    if len(argv) != 3:
        print(f"Usage: {argv[0]} <rom-or-prepared.nds> <output_ov0_full.bin>", file=sys.stderr)
        return 2
    rom_path = Path(argv[1])
    out_path = Path(argv[2])
    if not rom_path.is_file():
        print(f"ROM not found: {rom_path}", file=sys.stderr)
        return 2
    try:
        image = build_ov0_full(rom_path)
    except Exception as exc:  # noqa: BLE001
        print(f"Failed to build overlay-0 image: {exc}", file=sys.stderr)
        return 1
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_bytes(image)
    print(f"wrote {out_path} ({len(image)} bytes)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
