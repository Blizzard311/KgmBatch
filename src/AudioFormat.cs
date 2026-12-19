using System;
using System.Threading;

// Probe headers and packet boundaries, including the last FLAC frame. Seek past large tags and cover art.
internal sealed class AudioFormat
{
	private readonly AudioSource source;
	private readonly long length;
	private readonly byte[] header = new byte[255];
	private long remainingReads = 4096;
	private string failure = "音频格式无法识别";

	private AudioFormat(AudioSource source)
	{
		this.source = source;
		length = source.Length;
	}

	public static string Detect(AudioSource source, out string error, CancellationToken cancellation)
	{
		var probe = new AudioFormat(source);
		string format = probe.Detect(cancellation);
		error = format == null ? probe.failure : null;
		return format;
	}

	private bool Read(long offset, int count)
	{
		if (--remainingReads < 0 || offset < 0 || offset > length - count) return false;
		source.Read(offset, header, count);
		return true;
	}

	private bool Is(string marker, int offset = 0)
	{
		for (int i = 0; i < marker.Length; i++)
			if (header[offset + i] != marker[i]) return false;
		return true;
	}

	private uint BigEndian32(int offset) => (uint)header[offset] << 24 | (uint)header[offset + 1] << 16 |
		(uint)header[offset + 2] << 8 | header[offset + 3];

	private string Detect(CancellationToken cancellation)
	{
		if (!Read(0, 12)) return null;
		long start = 0;
		while (Is("ID3"))
		{
			if (header[3] < 2 || header[3] > 4) return null;
			int size = 0;
			for (int i = 6; i < 10; i++)
			{
				if (header[i] >= 128) return null;
				size = (size << 7) | header[i];
			}
			bool footer = header[3] == 4 && (header[5] & 0x10) != 0;
			start += 10 + size + (footer ? 10 : 0);
			if (!Read(start, 12)) return null;

			// Some taggers leave zero padding outside the size recorded in the ID3 header.
			while (header[0] == 0 && !Is("ftyp", 4))
			{
				int count = (int)Math.Min(header.Length, length - start);
				if (!Read(start, count)) return null;
				int padding = 0;
				while (padding < count && header[padding] == 0) padding++;
				start += padding;
				if (!Read(start, 12)) return null;
			}
		}
		if (Is("fLaC")) return IsFlac(start, cancellation) ? "flac" : null;
		if (Is("OggS")) return IsOgg(start, cancellation) ? "ogg" : null;
		if (Is("WAVE", 8) && (Is("RIFF") || Is("RF64"))) return IsWave(start) ? "wav" : null;
		if (Is("ftyp", 4)) return IsM4a(start) ? "m4a" : null;
		return IsMp3(start) ? "mp3" : null;
	}

	private static readonly Guid WavePcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
	private static readonly Guid WaveFloat = new Guid("00000003-0000-0010-8000-00aa00389b71");

	private bool IsWave(long start)
	{
		long pos = start + 12;
		long size = BitConverter.ToUInt32(header, 4);
		long dataSize = -1;
		if (Is("RF64"))
		{
			if (!Read(pos, 36) || !Is("ds64") || BitConverter.ToUInt32(header, 4) < 28) return false;
			size = BitConverter.ToInt64(header, 8);
			dataSize = BitConverter.ToInt64(header, 16);
		}
		if (size < 36 || size > length - start - 8) return false;
		long end = start + 8 + size;
		int alignment = 0;
		bool fixedSamples = false;
		while (pos <= end - 8 && Read(pos, 8))
		{
			pos += 8;
			long bytes = BitConverter.ToUInt32(header, 4);
			if (Is("data") && bytes == uint.MaxValue) bytes = dataSize;
			if (bytes < 0 || bytes > end - pos) return false;
			if (Is("data"))
			{
				if (alignment == 0 || bytes < alignment) return false;
				if (fixedSamples && bytes % alignment != 0)
				{
					failure = "WAV 数据未包含完整的采样帧";
					return false;
				}
				return true;
			}
			if (Is("fmt "))
			{
				if (bytes < 16 || !Read(pos, 16)) return false;
				int format = BitConverter.ToUInt16(header, 0);
				int channels = BitConverter.ToUInt16(header, 2);
				alignment = BitConverter.ToUInt16(header, 12);
				if (format == 0 || channels == 0 || BitConverter.ToUInt32(header, 4) == 0 || alignment == 0) return false;
				int bits = BitConverter.ToUInt16(header, 14);
				fixedSamples = format == 1 || format == 3;
				if (format == 0xfffe)
				{
					// WAVE_FORMAT_EXTENSIBLE stores the codec in the SubFormat GUID.
					if (bytes < 40 || !Read(pos, 40)) return false;
					int extra = BitConverter.ToUInt16(header, 16);
					if (extra < 22 || extra > bytes - 18) return false;
					var subFormat = new byte[16];
					Buffer.BlockCopy(header, 24, subFormat, 0, subFormat.Length);
					var codec = new Guid(subFormat);
					fixedSamples = codec == WavePcm || codec == WaveFloat;
				}
				if (fixedSamples && alignment != channels * ((bits + 7) / 8)) return false;
			}
			pos += bytes + (bytes & 1);
		}
		return false;
	}

	private bool IsFlac(long start, CancellationToken cancellation)
	{
		failure = "FLAC 文件头或元数据不完整";
		// STREAMINFO is mandatory. Follow metadata lengths to the first frame sync.
		if ((header[4] & 0x7f) != 0 || (BigEndian32(4) & 0xffffff) != 34) return false;
		if (!Read(start + 8, 18)) return false;
		int minBlock = header[0] << 8 | header[1];
		int maxBlock = header[2] << 8 | header[3];
		int minFrame = (int)(BigEndian32(4) >> 8);
		int maxFrame = (int)(BigEndian32(7) >> 8);
		uint sampleRate = BigEndian32(10) >> 12;
		int channels = ((header[12] >> 1) & 7) + 1;
		int depth = (int)((BigEndian32(10) >> 4) & 31) + 1;
		long samples = ((long)(header[13] & 15) << 32) | BigEndian32(14);
		if (minBlock < 16 || maxBlock < minBlock || sampleRate == 0) return false;
		long pos = start + 4;
		while (Read(pos, 4))
		{
			if ((header[0] & 0x7f) == 127) return false;
			pos += 4 + (BigEndian32(0) & 0xffffff);
			if ((header[0] & 0x80) != 0)
			{
				failure = "FLAC 首帧同步失败";
				if (!Read(pos, 10) || !IsFlacSync()) return false;
				failure = "FLAC 末帧校验或采样数不符";
				long audioEnd = FlacFrame.FindEnd(source, pos, minFrame, maxFrame, maxBlock,
					channels, depth, samples, cancellation);
				if (audioEnd < 0) return false;
				source.LimitLength(audioEnd);
				return true;
			}
		}
		return false;
	}

	private bool IsFlacSync() => header[0] == 0xff && (header[1] & 0xfe) == 0xf8 &&
		(header[2] >> 4) != 0 && (header[2] & 15) != 15 && (header[3] & 1) == 0;

	private bool IsOgg(long pos, CancellationToken cancellation)
	{
		int headers = -1;
		long packets = 0;
		uint serial = 0, sequence = 0;
		bool hasAudio = false;
		// Each page takes at least 27 bytes and two reads, plus one codec probe per file.
		remainingReads = 2 * ((length - pos) / 27) + 1;
		while (Read(pos, 27) && Is("OggS") && header[4] == 0 && (header[5] & 0xf8) == 0)
		{
			cancellation.ThrowIfCancellationRequested();
			bool last = (header[5] & 4) != 0;
			uint pageSerial = BitConverter.ToUInt32(header, 14);
			uint pageNumber = BitConverter.ToUInt32(header, 18);
			int segments = header[26];
			if (!Read(pos + 27, segments)) return false;
			bool incomplete = segments > 0 && header[segments - 1] == 255;
			pos += 27 + segments;
			int bytes = 0, completed = 0;
			for (int i = 0; i < segments; i++)
			{
				bytes += header[i];
				if (header[i] < 255) completed++;
			}
			if (bytes > length - pos) return false;
			if (headers < 0)
			{
				if (bytes < 9 || !Read(pos, 9)) return false;
				if (Is("\u0001vorbis")) headers = 3;
				else if (Is("OpusHead") || Is("Speex   ")) headers = 2;
				else if (Is("\u007fFLAC")) headers = 1 + (header[7] << 8) + header[8];
				else return false;
				serial = pageSerial;
				sequence = pageNumber;
				failure = "Ogg 音频页不完整或缺少结束页";
			}
			if (pageSerial == serial)
			{
				if (pageNumber != sequence) return false;
				sequence = unchecked(sequence + 1);
				packets += completed;
				if (packets > headers && bytes > 0) hasAudio = true;
				if (last) return hasAudio && !incomplete;
			}
			pos += bytes;
		}
		return false;
	}

	private static readonly int[] Mpeg1Rates = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
	private static readonly int[] Mpeg2Rates = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };
	private static readonly int[] SampleRates = { 44100, 48000, 32000 };

	private bool IsMp3(long start)
	{
		// Check the next frame at its calculated offset. A Xing/Info frame alone contains no music.
		int first = Mp3FrameSize();
		if (first == 0) return false;
		int version = header[1] & 0x18;
		int rate = header[2] & 0x0c;
		// Xing/Info is located after the MPEG header and side information.
		// The byte count, when present, covers the MPEG stream, excluding leading ID3 tags.
		bool mono = (header[3] & 0xc0) == 0xc0;
		int info = 4 + (version == 0x18 ? (mono ? 17 : 32) : (mono ? 9 : 17));
		if (first >= info + 16 && Read(start + info, 16) && (Is("Xing") || Is("Info")))
		{
			uint flags = BigEndian32(4);
			if ((flags & 2) != 0 && BigEndian32((flags & 1) == 0 ? 8 : 12) > length - start)
			{
				failure = "MP3 音频短于 Xing/Info 声明的长度";
				return false;
			}
		}
		if (!Read(start + first, 4) || (header[1] & 0x18) != version || (header[2] & 0x0c) != rate)
			return false;
		int second = Mp3FrameSize();
		return second > 0 && second <= length - start - first;
	}

	private int Mp3FrameSize()
	{
		if (header[0] != 0xff || (header[1] & 0xe6) != 0xe2) return 0;
		int version = (header[1] >> 3) & 3;
		int rate = (header[2] >> 2) & 3;
		int index = header[2] >> 4;
		if (version == 1 || rate == 3 || index == 15 || index == 0) return 0;
		int sampleRate = SampleRates[rate] >> (version == 3 ? 0 : version == 2 ? 1 : 2);
		int bitrate = version == 3 ? Mpeg1Rates[index] : Mpeg2Rates[index];
		return (version == 3 ? 144000 : 72000) * bitrate / sampleRate + ((header[2] >> 1) & 1);
	}

	// ISO BMFF sizes include the header. A size of 1 introduces a 64-bit size, 0 extends to EOF.
	private bool ReadBox(long pos, long end, out long payload, out long next)
	{
		payload = next = 0;
		if (end - pos < 8 || !Read(pos, 8)) return false;
		long size = BigEndian32(0);
		int prefix = 8;
		if (size == 1)
		{
			if (end - pos < 16 || !Read(pos, 16)) return false;
			size = ((long)BigEndian32(8) << 32) | BigEndian32(12);
			prefix = 16;
		}
		else if (size == 0) size = length - pos;
		if (size < prefix || size > end - pos) return false;
		payload = pos + prefix;
		next = pos + size;
		return true;
	}

	private bool IsM4a(long pos)
	{
		if (!ReadBox(pos, length, out long content, out long next) || next - content < 8) return false;
		bool audio = false, data = false;
		while (ReadBox(next, length, out content, out next))
		{
			if (Is("mdat", 4) && next > content) data = true;
			if (Is("moov", 4)) audio = HasAudioTrack(content, next, 0);
			if (audio && data) return true;
		}
		return false;
	}

	private static readonly string[] TrackBoxes = { "trak", "mdia", "hdlr" };

	private bool HasAudioTrack(long pos, long end, int depth)
	{
		while (ReadBox(pos, end, out long content, out pos))
		{
			if (!Is(TrackBoxes[depth], 4)) continue;
			if (depth + 1 == TrackBoxes.Length)
				return pos - content >= 12 && Read(content + 8, 4) && Is("soun");
			if (HasAudioTrack(content, pos, depth + 1)) return true;
		}
		return false;
	}
}
