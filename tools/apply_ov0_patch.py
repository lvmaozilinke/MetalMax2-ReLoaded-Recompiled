import struct, sys
from pathlib import Path
rom_path = Path(sys.argv[1])
img = Path(sys.argv[2]).read_bytes()
rom = bytearray(rom_path.read_bytes())
fat = struct.unpack_from('<I', rom, 0x48)[0]
ovt = struct.unpack_from('<I', rom, 0x50)[0]
id_, ram, ram_sz, bss_sz, s_init, s_end, fid, flags = struct.unpack_from('<8I', rom, ovt)
fs, fe = struct.unpack_from('<2I', rom, fat + fid * 8)
if fe - fs != len(img):
    raise SystemExit(f'ov0 size mismatch: rom {fe-fs:#x} != {len(img):#x}')
rom[fs:fe] = img
rom_path.write_bytes(bytes(rom))
print(f'patched ov0 in {rom_path} at {fs:#x} ({len(img):#x} bytes)')
