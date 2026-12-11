from pathlib import Path
import mmap
import struct
import zlib

source = Path("build/LeiGodSetup.11.3.3.2.exe")
magic = b"7z\xbc\xaf\x27\x1c"
with source.open("rb") as handle, mmap.mmap(handle.fileno(), 0, access=mmap.ACCESS_READ) as data:
    index = data.find(magic)
    while index >= 0 and index + 32 < len(data):
        start_crc, next_offset, next_size, next_crc = struct.unpack_from("<IQQI", data, index + 8)
        end = index + 32 + next_offset + next_size
        if (data[index + 6] == 0 and zlib.crc32(data[index + 12:index + 32]) == start_crc
                and index + 32 < end <= len(data)
                and zlib.crc32(data[end - next_size:end]) == next_crc):
            target = Path("build") / ("payload-%x.7z" % index)
            with target.open("wb") as out:
                out.write(memoryview(data)[index:end])
            print(target, end - index)
        index = data.find(magic, index + len(magic))
