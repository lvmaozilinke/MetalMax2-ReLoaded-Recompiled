#!/usr/bin/env python3
"""Generate recomp/mm2r_arm9_with_ov.xmap from build/mm2r_for_recomp.nds.

Uses:
  - NitroSDK ModuleParams & autoload table (for .main, .ITCM, .DTCM)
  - Entry points, IRQ/reset vectors, sinit/.ctor tables
  - Thumb push {..., lr} & ARM stmdb sp!, {..., lr} prologue scans
  - Recursive BL/BLX/B reachability closure
  - PC-relative literal pool exclusion
  - Optional recomp/fixups_arm9.json for deterministic overrides
"""
import json
import os
import struct
import sys
from pathlib import Path
from capstone import Cs, CS_ARCH_ARM, CS_MODE_ARM, CS_MODE_THUMB
from capstone.arm import ARM_OP_IMM, ARM_OP_MEM, ARM_REG_PC

ROOT = Path(__file__).resolve().parent.parent
ROM_PATH = ROOT / "build" / "mm2r_for_recomp.nds"
XMAP_OUT = ROOT / "recomp" / "mm2r_arm9_with_ov.xmap"
FIXUPS_PATH = ROOT / "recomp" / "fixups_arm9.json"


def blz_decompress_arm9(arm9_raw: bytes, dest_field_off: int = 0xB9C, ram_base: int = 0x02000000) -> bytes:
    dest = struct.unpack_from("<I", arm9_raw, dest_field_off)[0]
    dest_off = dest - ram_base
    header, decoded_len = struct.unpack_from("<2I", arm9_raw, dest_off - 8)
    comp_len = header & 0xFFFFFF
    extra = (header >> 24) & 0xFF
    prefix = dest_off - comp_len
    out = bytearray(comp_len + decoded_len)
    read = dest_off - extra
    write = len(out)
    while read > prefix:
        read -= 1
        flags = arm9_raw[read]
        for _ in range(8):
            if flags & 0x80:
                a = arm9_raw[read - 1]
                b = arm9_raw[read - 2]
                read -= 2
                dist = (((a << 8) | b) & 0xFFF) + 3
                length = (a >> 4) + 3
                for _ in range(length):
                    write -= 1
                    out[write] = out[write + dist]
            else:
                read -= 1
                write -= 1
                out[write] = arm9_raw[read]
            flags = (flags << 1) & 0xFF
            if read <= prefix:
                break
    assert write == 0, f"BLZ decompression failed: write={write}"
    return bytes(arm9_raw[:prefix]) + bytes(out)


def is_thumb_bl_pair(data: bytes, off: int) -> bool:
    if off + 4 > len(data):
        return False
    h1, h2 = struct.unpack_from("<HH", data, off)
    return (h1 & 0xF800) == 0xF000 and (h2 & 0xE800) == 0xE800


def is_valid_arm_branch_or_prologue(word: int) -> bool:
    # stmdb sp!, {..., lr}
    if (word & 0xFFFFC000) == 0xE92D4000:
        return True
    return False


def discover_region(
    name: str,
    data: bytes,
    base: int,
    seeds: list[tuple[int, bool]],
    code_end: int | None = None,
    scan_prologues: bool = True,
    fixup: dict | None = None,
    prefix: str = "FUN_",
) -> list[tuple[int, int, bool, str]]:
    """Return sorted list of (addr, size, is_thumb, func_name)."""
    if code_end is None:
        code_end = base + len(data)
    limit = min(code_end, base + len(data))

    md_arm = Cs(CS_ARCH_ARM, CS_MODE_ARM)
    md_arm.detail = True
    md_thumb = Cs(CS_ARCH_ARM, CS_MODE_THUMB)
    md_thumb.detail = True

    fixup = fixup or {}
    drop_set = {int(x, 0) for x in fixup.get("drop", [])}
    force_mode = {int(k, 0): v for k, v in fixup.get("mode", {}).items()}
    extra_funcs = {int(k, 0): v for k, v in fixup.get("extra", {}).items()}
    size_overrides = {int(k, 0): int(v, 0) if isinstance(v, str) else v for k, v in fixup.get("sizes", {}).items()}
    data_ranges = [(int(a, 0), int(b, 0)) for a, b in fixup.get("data_ranges", [])]

    def in_data_range(addr: int) -> bool:
        return any(a <= addr < b for a, b in data_ranges)

    funcs: dict[int, bool] = {}

    def add_seed(addr: int, is_thumb: bool, force: bool = False):
        addr &= ~1
        if not (base <= addr < limit):
            return
        if not force and (addr in drop_set or in_data_range(addr)):
            return
        if addr in force_mode:
            is_thumb = force_mode[addr] == "thumb"
        if not is_thumb and (addr & 3) != 0:
            return
        if is_thumb and (addr & 1) != 0:
            return
        if addr not in funcs:
            funcs[addr] = is_thumb

    for a, th in seeds:
        add_seed(a, th)

    for a, m in extra_funcs.items():
        add_seed(a, m == "thumb", force=True)

    # Scan prologues inside code area
    if scan_prologues:
        # First scan ARM stmdb sp!, {..., lr} so ARM functions are registered before Thumb scan
        arm_ranges = []
        for off in range(0, limit - base - 4, 4):
            addr = base + off
            if addr in drop_set or in_data_range(addr):
                continue
            w = struct.unpack_from("<I", data, off)[0]
            if (w & 0xFFFF8000) == 0xE92D0000 and (w & 0x4000) != 0:
                add_seed(addr, False)
                arm_ranges.append(addr)

        # Thumb push {..., lr} (0xB5xx, excluding 0xB500 and RAM pointer words / LUTs)
        for off in range(0, limit - base - 2, 2):
            addr = base + off
            if addr in drop_set or in_data_range(addr):
                continue
            h = struct.unpack_from("<H", data, off)[0]
            if (h & 0xFF00) == 0xB500 and h != 0xB500:
                # Reject if enclosing aligned 32-bit word looks like a RAM pointer (0x01xxxxxx..0x04xxxxxx)
                w_off = off & ~3
                if w_off + 4 <= len(data):
                    w = struct.unpack_from("<I", data, w_off)[0]
                    hi = w >> 24
                    if hi in (0x01, 0x02, 0x03, 0x04) and (off & 2) == 0:
                        continue
                    if (off & 2) == 2 and (w & 0x00FF0000) >> 16 in (0x01, 0x02, 0x03, 0x04) and hi == 0xB5:
                        continue
                    # Reject monotonic LUT bytes like b6 b5 b5 b4
                    b0, b1, b2, b3 = data[w_off : w_off + 4]
                    if abs(b0 - b1) <= 2 and abs(b1 - b2) <= 2 and abs(b2 - b3) <= 2:
                        continue
                add_seed(addr, True)

    # Walk code to find BL/BLX targets & literal pools
    visited = set()
    lit_addrs = set()
    changed = True
    while changed:
        changed = False
        for start in sorted(list(funcs.keys())):
            if start in visited:
                continue
            visited.add(start)
            is_thumb = funcs[start]
            queue = [start]
            seen_pc = set()
            steps = 0
            max_steps = 8000
            while queue and steps < max_steps:
                pc = queue.pop()
                if pc in seen_pc or not (start <= pc < limit) or in_data_range(pc):
                    continue
                off = pc - base
                if is_thumb:
                    if off + 2 > len(data):
                        continue
                    if is_thumb_bl_pair(data, off):
                        insns = list(md_thumb.disasm(data[off : off + 4], pc))
                    else:
                        h = struct.unpack_from("<H", data, off)[0]
                        if (h & 0xF800) in (0xE800, 0xF000, 0xF800):
                            continue
                        insns = list(md_thumb.disasm(data[off : off + 2], pc))
                else:
                    if off + 4 > len(data):
                        continue
                    insns = list(md_arm.disasm(data[off : off + 4], pc))

                if not insns:
                    continue
                insn = insns[0]
                seen_pc.add(pc)
                steps += 1

                for op in insn.operands:
                    if op.type == ARM_OP_MEM and op.mem.base == ARM_REG_PC:
                        base_pc = (pc + 4) & ~3 if is_thumb else pc + 8
                        lit_addr = base_pc + op.mem.disp
                        if base <= lit_addr <= limit - 4:
                            lit_addrs.add(lit_addr)
                            # Auto-seed verified Thumb function pointers loaded from literal pools
                            val = struct.unpack_from("<I", data, lit_addr - base)[0]
                            if (val & 1) == 1:
                                tgt = val & ~1
                                if (
                                    base + 2 <= tgt < limit
                                    and tgt not in funcs
                                    and tgt not in lit_addrs
                                    and tgt not in drop_set
                                    and not in_data_range(tgt)
                                ):
                                    prev_h = struct.unpack_from("<H", data, tgt - 2 - base)[0]
                                    cur_h = struct.unpack_from("<H", data, tgt - base)[0]
                                    if (
                                        cur_h not in (0x0000, 0xFFFF)
                                        and (
                                            prev_h in (0x4770, 0x0000, 0x46C0)
                                            or (prev_h & 0xFF00) == 0xBD00
                                            or (tgt - 4 >= base and (tgt - 4) in lit_addrs)
                                        )
                                    ):
                                        add_seed(tgt, True)
                                        changed = True

                mnem = insn.mnemonic
                if mnem in ("bl", "blx") and len(insn.operands) == 1 and insn.operands[0].type == ARM_OP_IMM:
                    tgt = insn.operands[0].imm & ~1
                    t_th = (not is_thumb) if mnem == "blx" else is_thumb
                    if base <= tgt < limit and tgt not in funcs and tgt not in drop_set and not in_data_range(tgt):
                        add_seed(tgt, t_th)
                        changed = True
                    queue.append(pc + insn.size)
                elif mnem == "b" and len(insn.operands) == 1 and insn.operands[0].type == ARM_OP_IMM:
                    tgt = insn.operands[0].imm
                    if start <= tgt < limit and tgt not in funcs:
                        queue.append(tgt)
                elif mnem.startswith("b") and len(insn.operands) == 1 and insn.operands[0].type == ARM_OP_IMM:
                    tgt = insn.operands[0].imm
                    if start <= tgt < limit and tgt not in funcs:
                        queue.append(tgt)
                    queue.append(pc + insn.size)
                elif mnem == "bx":
                    # Conditional bx doesn't terminate unless unconditional
                    if mnem == "bx" and (not is_thumb) and (struct.unpack_from("<I", data, off)[0] >> 28) != 0xE:
                        queue.append(pc + insn.size)
                    continue
                elif mnem == "pop" and "pc" in insn.op_str:
                    continue
                elif mnem.startswith("ldm") and "pc" in insn.op_str:
                    if not is_thumb and (struct.unpack_from("<I", data, off)[0] >> 28) != 0xE:
                        queue.append(pc + insn.size)
                    continue
                elif mnem in ("mov", "ldr", "add", "sub") and insn.op_str.startswith("pc,"):
                    if not is_thumb and (struct.unpack_from("<I", data, off)[0] >> 28) != 0xE:
                        queue.append(pc + insn.size)
                    continue
                else:
                    queue.append(pc + insn.size)

    # Remove literal pool hits unless explicitly forced in extra_funcs
    for la in lit_addrs:
        if la not in extra_funcs:
            funcs.pop(la, None)
        if (la + 2) not in extra_funcs:
            funcs.pop(la + 2, None)

    for d in drop_set:
        funcs.pop(d, None)

    starts = sorted(funcs.keys())
    entries = []
    for idx, st in enumerate(starts):
        if st in size_overrides:
            sz = size_overrides[st]
        else:
            nxt = starts[idx + 1] if idx + 1 < len(starts) else limit
            sz = nxt - st
        if sz <= 0:
            continue
        entries.append((st, sz, funcs[st], f"{prefix}{st:08X}"))
    return entries


def find_main_code_end(arm9: bytes, base: int) -> int:
    """Heuristically find where .text ends and .rodata/.data begins in .main.
    Look for the last ARM/Thumb return or prologue before large data tables,
    or use the NitroSDK autoload_start if code spans most of static binary.
    For NitroSDK games, .rodata is typically right after .text and .data follows.
    We can find the end of .text by scanning backwards from autoload_start or using
    known patterns — here we find the last push/stmdb with high density."""
    # NitroSDK places .text first, then .rodata, then .data, then autoload image.
    # Scan in 0x1000-byte windows for ARM/Thumb code density.
    # Better: check ModuleParams or find where last BL target lies.
    return base + len(arm9)


def scan_bl_targets(data: bytes, base: int, end: int) -> set[int]:
    """Quickly find all ARM/Thumb BL/BLX targets inside [base, end)."""
    targets = set()
    # Note: we rely on discover_region closure for accurate decoding; this is only for heuristics.
    return targets


def emit_section_symbols(lines: list[str], obj_name: str, entries: list[tuple[int, int, bool, str]]):
    cur_thumb = None
    for st, sz, th, name in entries:
        if cur_thumb is None or cur_thumb != th:
            marker = "$t" if th else "$a"
            lines.append(f"  {st:08X} 00000000 .text\t{marker}\t({obj_name})")
            cur_thumb = th
        lines.append(f"  {st:08X} {sz:08X} .text\t{name}\t({obj_name})")


def main():
    rom = ROM_PATH.read_bytes()
    a9_off, a9_ent, a9_ram, a9_sz = struct.unpack_from("<4I", rom, 0x20)
    fat_off, fat_sz = struct.unpack_from("<2I", rom, 0x48)
    ovt_off, ovt_sz = struct.unpack_from("<2I", rom, 0x50)

    arm9 = blz_decompress_arm9(rom[a9_off : a9_off + a9_sz])
    al_list, al_end, al_start, bss_s, bss_e = struct.unpack_from("<5I", arm9, 0xB88)
    itcm_addr, itcm_sz, itcm_bss = struct.unpack_from("<3I", arm9, al_list - a9_ram)
    dtcm_addr, dtcm_sz, dtcm_bss = struct.unpack_from("<3I", arm9, al_list - a9_ram + 12)

    itcm_off = al_start - a9_ram
    itcm_data = arm9[itcm_off : itcm_off + itcm_sz]

    fixups = {}
    if FIXUPS_PATH.exists():
        fixups = json.loads(FIXUPS_PATH.read_text(encoding="utf-8"))

    main_fixup = fixups.get("main", {})
    itcm_fixup = fixups.get("ITCM", {})

    # Static binary size is len(arm9)
    static_size = len(arm9)
    main_code_end = int(main_fixup["code_end"], 0) if "code_end" in main_fixup else al_start

    # Seed .main with entry point and any ARM branch targets in header vector area
    main_seeds = [(a9_ent, False)]
    # Also seed verified Thumb function pointers from .rodata/.data (vtables & callback tables)
    # and the sinit/ctor pool around 0x020F3C68..0x020F4800.
    for a in range(main_code_end, static_size + a9_ram, 4):
        v = struct.unpack_from("<I", arm9, a - a9_ram)[0]
        if (v & 1) == 1 and a9_ram + 0x802 <= (v & ~1) < main_code_end:
            tgt = v & ~1
            prev_h = struct.unpack_from("<H", arm9, tgt - 2 - a9_ram)[0]
            prev_w = struct.unpack_from("<I", arm9, tgt - 4 - a9_ram)[0]
            cur_h = struct.unpack_from("<H", arm9, tgt - a9_ram)[0]
            if cur_h not in (0x0000, 0xFFFF) and (
                prev_h in (0x4770, 0x0000, 0x46C0)
                or (prev_h & 0xFF00) == 0xBD00
                or ((tgt & 3) == 0 and (prev_w >> 24) in (0x01, 0x02, 0x03, 0x04) and cur_h != 0xB500)
            ):
                main_seeds.append((tgt, True))
    # Explicit sinit leaf constructors that follow a literal pool word
    for sinit_a in (0x02027C60, 0x020ADE2C):
        main_seeds.append((sinit_a, True))
    # Auto-seed 12-byte Thumb IRQ/callback trampolines:
    # ldr r3, [pc, #4] (4B01); movs r0, #imm (20xx); bx r3 (4718)
    for a in range(a9_ram + 0x800, main_code_end - 6, 2):
        h0, h1, h2 = struct.unpack_from("<HHH", arm9, a - a9_ram)
        if h0 == 0x4B01 and (h1 & 0xFF00) == 0x2000 and h2 == 0x4718:
            main_seeds.append((a, True))
    # Check CRT0 startup code at 0x02000800 for BL calls
    main_entries = discover_region(
        "main",
        arm9,
        a9_ram,
        main_seeds,
        code_end=main_code_end,
        scan_prologues=True,
        fixup=main_fixup,
        prefix="FUN_",
    )

    itcm_seeds = [(itcm_addr, False)]
    itcm_entries = discover_region(
        "ITCM",
        itcm_data,
        itcm_addr,
        itcm_seeds,
        code_end=itcm_addr + itcm_sz,
        scan_prologues=True,
        fixup=itcm_fixup,
        prefix="FUN_",
    )

    # Additional autoload regions (beyond ITCM and DTCM): code/data images copied into RAM at boot
    # (used by translation/hack ROMs that inject a runtime library above the overlay area).
    autoload_count = (al_end - al_list) // 12
    extra_autoloads = []
    autoload_off = itcm_off + itcm_sz + dtcm_sz
    for idx in range(2, autoload_count):
        al_addr, al_size, al_bss = struct.unpack_from("<3I", arm9, al_list - a9_ram + idx * 12)
        al_data = arm9[autoload_off:autoload_off + al_size]
        autoload_off += al_size
        name = f"AL{idx}"
        al_fixup = fixups.get(name, {})
        al_seeds = [(al_addr, True)]
        al_entries = discover_region(
            name,
            al_data,
            al_addr,
            al_seeds,
            code_end=int(al_fixup["code_end"], 0) if "code_end" in al_fixup else al_addr + al_size,
            scan_prologues=al_fixup.get("scan_prologues", True),
            fixup=al_fixup,
            prefix=f"{name}_FUN_",
        )
        extra_autoloads.append((name, al_addr, al_size, al_entries))

    lines = [
        f"#>{a9_ram:08X} SDK_STATIC_START (linker command file)",
        f"#>{a9_ram:08X} SDK_STATIC_TEXT_START (linker command file)",
        f"#>{static_size:08X} SDK_STATIC_SIZE (linker command file)",
        f"#>{al_start:08X} SDK_AUTOLOAD_START (linker command file)",
        f"#>{al_list:08X} SDK_AUTOLOAD_LIST (linker command file)",
        f"#>{al_end:08X} SDK_AUTOLOAD_LIST_END (linker command file)",
        "",
        "# .main",
    ]
    emit_section_symbols(lines, "main.o", main_entries)
    arm_n = sum(1 for _, _, th, _ in main_entries if not th)
    th_n = sum(1 for _, _, th, _ in main_entries if th)
    print(f".main: 0x{a9_ram:08X}..0x{main_code_end:08X} -> {len(main_entries)} funcs ({arm_n} ARM, {th_n} Thumb)")

    lines.extend([
        "",
        "# .ITCM",
        f"#>{itcm_addr:08X} SDK_AUTOLOAD.ITCM.START (linker command file)",
        f"#>{itcm_addr + itcm_sz:08X} SDK_AUTOLOAD.ITCM.END (linker command file)",
        f"#>{itcm_sz:08X} SDK_AUTOLOAD.ITCM.SIZE (linker command file)",
    ])
    emit_section_symbols(lines, "itcm.o", itcm_entries)
    arm_n = sum(1 for _, _, th, _ in itcm_entries if not th)
    th_n = sum(1 for _, _, th, _ in itcm_entries if th)
    print(f".ITCM: 0x{itcm_addr:08X}..0x{itcm_addr + itcm_sz:08X} -> {len(itcm_entries)} funcs ({arm_n} ARM, {th_n} Thumb)")

    for name, al_addr, al_size, entries in extra_autoloads:
        lines.extend([
            "",
            f"# .{name}",
            f"#>{al_addr:08X} SDK_AUTOLOAD.{name}.START (linker command file)",
            f"#>{al_addr + al_size:08X} SDK_AUTOLOAD.{name}.END (linker command file)",
            f"#{al_size:08X} SDK_AUTOLOAD.{name}.SIZE (linker command file)",
        ])
        emit_section_symbols(lines, f"{name.lower()}.o", entries)
        arm_n = sum(1 for _, _, th, _ in entries if not th)
        th_n = sum(1 for _, _, th, _ in entries if th)
        print(f".{name}: 0x{al_addr:08X}..0x{al_addr + al_size:08X} -> {len(entries)} funcs ({arm_n} ARM, {th_n} Thumb)")

    lines.extend([
        "",
        "# .DTCM",
        f"#>{dtcm_addr:08X} SDK_AUTOLOAD.DTCM.START (linker command file)",
        f"#>{dtcm_sz:08X} SDK_AUTOLOAD.DTCM.SIZE (linker command file)",
    ])

    # Overlays (already decompressed in mm2r_for_recomp.nds)
    ov_count = ovt_sz // 32
    for oid in range(ov_count):
        id_, ram, ram_sz, bss_sz, s_init, s_end, fid, flags = struct.unpack_from("<8I", rom, ovt_off + oid * 32)
        f_start, f_end = struct.unpack_from("<2I", rom, fat_off + fid * 8)
        ov_data = rom[f_start:f_end]
        assert len(ov_data) == ram_sz, f"ov{id_} not decompressed: {len(ov_data):#x} != {ram_sz:#x}"

        ov_fixup = fixups.get(f"ov{id_}", {})
        ov_seeds = []
        if ram <= s_init < s_end <= ram + ram_sz:
            for p_off in range(s_init - ram, s_end - ram, 4):
                ptr = struct.unpack_from("<I", ov_data, p_off)[0]
                if ptr != 0:
                    ov_seeds.append((ptr & ~1, (ptr & 1) != 0))
        # Seed start if looks like code (entry/exit bx lr pair at ram and ram+4)
        if ov_data[:8] == bytes.fromhex("7047000070470000"):
            ov_seeds.append((ram, True))
            ov_seeds.append((ram + 4, True))
        elif ov_data[:4] == bytes.fromhex("70470000"):
            ov_seeds.append((ram, True))

        ov_entries = discover_region(
            f"ov{id_}",
            ov_data,
            ram,
            ov_seeds,
            code_end=int(ov_fixup["code_end"], 0) if "code_end" in ov_fixup else (ram + ram_sz),
            scan_prologues=ov_fixup.get("scan_prologues", True),
            fixup=ov_fixup,
            prefix=f"OV{id_}_FUN_",
        )
        arm_n = sum(1 for _, _, th, _ in ov_entries if not th)
        th_n = sum(1 for _, _, th, _ in ov_entries if th)
        print(f".ov{id_}: 0x{ram:08X} size=0x{ram_sz:X} -> {len(ov_entries)} funcs ({arm_n} ARM, {th_n} Thumb)")

        lines.extend([
            "",
            f"# .ov{id_}",
            f"#>{id_:08X} SDK_OVERLAY.ov{id_}.ID (linker command file)",
            f"#>{ram:08X} SDK_OVERLAY.ov{id_}.START (linker command file)",
            f"#>{ram_sz:08X} SDK_OVERLAY.ov{id_}.SIZE (linker command file)",
        ])
        emit_section_symbols(lines, f"ov{id_}.o", ov_entries)

    XMAP_OUT.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
    print(f"Wrote {XMAP_OUT}")


if __name__ == "__main__":
    main()
