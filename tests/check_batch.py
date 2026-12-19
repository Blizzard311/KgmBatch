"""Run the release EXE under Mono on Linux, with generated audio and a local stand-in for kgg-dec."""

import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile


def generate(directory, name, *options):
    path = directory / name
    subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=duration=0.2",
                    *options, str(path)], check=True)
    return path.read_bytes()


def check_license(exe):
    src = Path(__file__).resolve().parents[1] / "src"
    text = subprocess.check_output(["mono", str(exe), "--license"], timeout=10, text=True, encoding="utf-8-sig")
    assert text.startswith("第三方许可\nKgmBatch v") and " · Blizzard311" in text
    assert "项目版本　v0.5.1" in text and "kgg-dec v0.1 " not in text
    assert "Copyright (c) 2024 LSR" in text and "版权与使用声明" in text
    offset = text.index("开源许可证全文")
    for name in ("APACHE_LICENSE", "KGGDEC_LICENSE", "KGGDEC_TOOLCHAIN_LICENSE"):
        original = (src / name).read_text(encoding="utf-8-sig")
        offset = text.index(original, offset) + len(original)
    print("PASS third-party notices and complete license texts")


def check_dependencies(exe, directory):
    directory.mkdir()
    app = directory / "KgmBatch.exe"
    shutil.copyfile(exe, app)
    (directory / "test.kgg").write_bytes(b"test")

    def dll_header(machine, optional_size, magic):
        data = bytearray(512)
        data[:2] = b"MZ"
        struct.pack_into("<I", data, 0x3c, 64)
        struct.pack_into("<4sHHIIIHHH", data, 64, b"PE\0\0", machine, 1, 0, 0, 0, optional_size, 0x2002, magic)
        return data

    for content, message in [
        (None, "需要从酷狗目录里复制infra.dll才能正常使用"),
        (b"", "infra.dll 文件无效或已损坏，请从酷狗目录重新复制"),
        (b"MZ" + bytes(8), "infra.dll 文件无效或已损坏，请从酷狗目录重新复制"),
        (dll_header(0x8664, 240, 0x20b), "infra.dll 位数不匹配，请使用酷狗的 32 位版本"),
        (dll_header(0x14c, 224, 0x10b), "infra.dll 缺少必要接口，请更换兼容的 32 位版本"),
    ]:
        if content is not None:
            (directory / "infra.dll").write_bytes(content)
        result = subprocess.run(["mono", str(app), "--batch"], cwd=directory, timeout=10,
                                capture_output=True, text=True)
        log = (directory / "一键解密.log").read_text(encoding="utf-8-sig")
        error = f"失败: test.kgg（{message}）"
        assert result.returncode == 1 and error in result.stdout and error in log, (result.stdout, result.stderr)
    print("PASS infra.dll diagnostics")


def check(exe, directory):
    app = directory / "KgmBatch.exe"
    shutil.copyfile(exe, app)
    data = directory / "fixtures"
    temp = directory / "temp"
    data.mkdir()
    temp.mkdir()

    # A 44-byte KGM header followed by eight silent PCM samples packed with KgmWasm.
    (directory / "原曲.kgm").write_bytes(bytes.fromhex(
        "7cd532eb86027f4ba8afa68e0fff99142c00000000000000000000000104070a0d101316191c1f2225282b2e"
        "cb081c9e90bf6b9abd7e58665535d2393f3f318ab2b399a4b17a3ed1f89af7436589efa195a59016ffdea4a1"
        "fa4f1b721dc1694fbae6e36b0ce0cf1b"))
    (directory / "原曲.wav").write_bytes(b"keep")
    pcm = bytes.fromhex("524946463400000057415645666d74201000000001000100401f0000803e0000020010006461746110000000")
    expected = {"原曲.wav": b"keep", "原曲 (2).wav": pcm + bytes(16)}

    for ext in ("wav", "flac", "ogg", "mp3"):
        expected[f"sample-{ext}.{ext}"] = generate(data, f"sample.{ext}")
    expected["rf64.wav"] = generate(data, "rf64.wav", "-rf64", "always")
    expected["opus.ogg"] = generate(data, "opus.ogg", "-c:a", "libopus")
    m4a = generate(data, "fragment.m4a", "-c:a", "aac", "-movflags", "+empty_moov+frag_keyframe+default_base_moof")
    extended = struct.pack(">I4sQ", 1, b"ftyp", int.from_bytes(m4a[:4], "big") + 8) + m4a[8:]
    expected["extended.m4a"] = extended
    flac = expected["sample-flac.flac"]
    # Remove an entire frame so the previous frame's CRC is still valid.
    positions = subprocess.check_output(["ffprobe", "-v", "error", "-select_streams", "a:0",
                                         "-show_entries", "packet=pos", "-of", "csv=p=0", data / "sample.flac"]).splitlines()
    assert len(positions) >= 2
    expected["tagged.flac"] = b"ID3\x04" + bytes(6) + flac
    mp3 = expected["sample-mp3.mp3"]
    assert mp3.startswith(b"ID3")
    tag_length = 10 + sum(byte << (7 * (3 - i)) for i, byte in enumerate(mp3[6:10]))
    tag = mp3[:tag_length]
    expected["double-id3.mp3"] = tag + mp3
    expected["padded.mp3"] = tag + bytes(512) + mp3[tag_length:]
    expected["fallback.ogg"] = expected["sample-ogg.ogg"]
    expected["vbr.mp3"] = generate(data, "vbr.mp3", "-q:a", "2")
    expected["no-xing.mp3"] = generate(data, "cbr.mp3", "-write_xing", "0")
    assert b"Info" in mp3 and b"Xing" in expected["vbr.mp3"]
    ogg = generate(data, "pages.ogg", "-page_duration", "20000")
    assert ogg.count(b"OggS") >= 5
    expected["pages.ogg"] = ogg
    # Small Opus packets can produce more than 131072 pages in a single track.
    long_ogg = data / "many-pages.ogg"
    subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=8000:cl=mono:d=328",
                    "-c:a", "libopus", "-frame_duration", "2.5", "-page_duration", "2500",
                    "-application", "lowdelay", str(long_ogg)], check=True)
    expected["many-pages.ogg"] = long_ogg.read_bytes()
    assert expected["many-pages.ogg"].count(b"OggS") > 131072
    expected["six.wav"] = generate(data, "six.wav", "-ac", "6")
    expected["float.wav"] = generate(data, "float.wav", "-c:a", "pcm_f32le")
    for name, contents in expected.items():
        if not name.startswith("原曲"):
            (directory / (Path(name).stem + ".kgg")).write_bytes(contents)

    # Three synthetic silent 96 kHz FLAC frames (4096 + 4096 + 2980 samples).
    # The KGMA payload was packed using the same test key as the WAV fixture.
    silence = bytes.fromhex(
        "664c614380000022100010000000100000121770037000002ba4e12b93427abded9d6f0ff29e144138a1"
        "fff8cb1c00400000000000000000fb5bfff8cb1c01470000000000000000886ffff87b1c020ba3bb0000000000000000e5da")
    header = bytearray((directory / "原曲.kgm").read_bytes()[:44])
    struct.pack_into("<II", header, 16, 1024, 3)
    payload = bytes.fromhex(
        "bf5d4bcb64bf6b988a2f7e735388f6192f0d56fa90c388a46a71cf4adb262d2e7ac4605e63aaf036576f"
        "abd981931b321dc1694fbae6e36b470bc063d13121896cfb41b9348db14c68fc9e68bb01d04e33e11bf1a263ba7e276fc754")
    trailer = bytes(range(30))
    inputs = {"extra.kgma": header.ljust(1024, b"\0") + payload + trailer, "extra-helper.kgg": flac + trailer}
    # Stereo silence at 44.1 kHz, 128 full blocks followed by a 17-byte frame
    # with 1746 samples. A zero immediately after the CRC also gives a zero
    # CRC, so searching for checksum matches alone cannot identify the end.
    path = data / "quiet.flac"
    subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=44100:cl=stereo",
                    "-af", f"atrim=end_sample={128 * 4096 + 1746}", "-frame_size", "4096",
                    "-c:a", "flac", "-sample_fmt", "s16", str(path)], check=True)
    quiet = path.read_bytes()
    inputs["quiet.kgg"] = quiet + bytes(range(15))
    expected["quiet.flac"] = quiet
    inputs["variable.kgg"] = flac + b"\xff\xf8" + bytes(75)
    expected["variable.flac"] = flac
    inputs["padding.kgg"] = flac + bytes(65536)
    expected["padding.flac"] = flac
    for name, contents in inputs.items():
        (directory / name).write_bytes(contents)
    expected["extra.flac"] = silence
    expected["extra-helper.flac"] = flac

    def partial_sample(wav):
        data = bytearray(wav)
        size = data.index(b"data") + 4
        struct.pack_into("<I", data, size, struct.unpack_from("<I", data, size)[0] - 1)
        return data

    last_page = ogg.rindex(b"OggS")
    previous_page = ogg.rindex(b"OggS", 0, last_page)
    unfinished = bytearray(ogg)
    last_segment = last_page + 26 + ogg[last_page + 26]
    unfinished.extend(bytes(255 - ogg[last_segment]))
    unfinished[last_segment] = 255
    invalid_fmt = bytearray(expected["six.wav"])
    struct.pack_into("<H", invalid_fmt, invalid_fmt.index(b"fmt ") + 24, 23)
    broken = {
        "cut-ogg": ogg[:-1],
        "unfinished-ogg": unfinished,
        "lost-ogg-end": ogg[:last_page],
        "lost-ogg-page": ogg[:previous_page] + ogg[last_page:],
        "cut-info": mp3[:-100],
        "cut-xing": expected["vbr.mp3"][:-1],
        "short-sample": partial_sample(expected["sample-wav.wav"]),
        "short-extensible": partial_sample(expected["six.wav"]),
        "short-float": partial_sample(expected["float.wav"]),
        "invalid-extensible-size": invalid_fmt,
        "text": b"helper failed",
        "empty-wave": b"RIFF\x24\0\0\0WAVE" + bytes(32),
        "short-wave": expected["sample-wav.wav"][:-1],
        "short-rf64": expected["rf64.wav"][:-1],
        "short-flac": flac[:44],
        "cut-flac": flac[:-115],
        "missing-flac-frame": flac[:int(positions[-1])],
        "bad-flac-crc": flac[:-1] + bytes([flac[-1] ^ 1]),
        "trailer-bad-crc": flac[:-1] + bytes([flac[-1] ^ 1]) + trailer,
        "trailer-truncated": flac[:-115] + trailer,
        "trailer-missing-frame": flac[:int(positions[-1])] + trailer,
        "quiet-bad-crc": quiet[:-1] + bytes([quiet[-1] ^ 1]) + bytes(range(15)),
        "quiet-cut": quiet[:-7] + bytes(range(15)),
        "quiet-missing": quiet[:-17] + bytes(range(15)),
        "unknown-total-with-trailer": flac[:21] + bytes([flac[21] & 0xf0]) + bytes(4) + flac[26:] + trailer,
        "bad-second-tag": tag + b"ID3\x04\0\0\x7f\x7f\x7f\x7f" + mp3,
        "short-ogg": expected["sample-ogg.ogg"][:28],
        "short-mp3": bytes.fromhex("fffb9000") + bytes(4096),
        "bad-size": extended[:8] + bytes([255]) * 8 + extended[16:],
        "no-media": m4a[:m4a.index(b"mdat") - 4],
    }
    for stem, contents in broken.items():
        (directory / (stem + ".kgg")).write_bytes(contents)

    # Deliberately mislabel the outputs, and supply two candidates for the same recording.
    helper = directory / "kgg-dec.exe"
    helper.write_text('''#!/bin/sh
set -eu
cd "$1"
for song in *.kgg; do
    cp "$song" "${song%.kgg}_kgg-dec.flac"
done
echo invalid > fallback_kgg-dec.flac
cp fallback.kgg fallback.ogg
''')
    helper.chmod(0o700)
    result = subprocess.run(["mono", str(app), "--batch"], cwd=directory, timeout=30,
                            env=dict(os.environ, TMPDIR=str(temp)), capture_output=True, text=True)
    summary = f"成功 {len(expected) - 1} 个，失败 {len(broken)} 个"
    assert result.returncode == 1 and summary in result.stdout, (result.stdout, result.stderr)
    actual = {p.name: p.read_bytes() for p in directory.iterdir() if p.suffix in (".flac", ".wav", ".mp3", ".ogg", ".m4a", ".bin")}
    assert actual == expected, f"Unexpected files or data: {list(actual)}"
    for name, contents in inputs.items():
        assert (directory / name).read_bytes() == contents, f"Input modified: {name}"
    for issue in ("FLAC 末帧校验或采样数不符", "WAV 数据未包含完整的采样帧",
                  "Ogg 音频页不完整或缺少结束页", "MP3 音频短于 Xing/Info 声明的长度"):
        assert issue in result.stdout, issue
    assert not list(temp.glob("KGMDecrypt-*")), "Staging directory survived"
    for name in expected:
        if name != "原曲.wav":
            subprocess.run(["ffmpeg", "-v", "error", "-xerror", "-i", str(directory / name),
                            "-map", "0:a:0", "-f", "null", "-"], check=True)
    print("PASS", summary)


if __name__ == "__main__":
    target = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parents[1] / "KgmBatch.exe"
    check_license(target)
    with tempfile.TemporaryDirectory(prefix="KgmBatch tests ") as work:
        check_dependencies(target, Path(work) / "dependencies")
        check(target, Path(work))
