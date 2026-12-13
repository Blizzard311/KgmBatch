using System;
using System.IO;
using System.Threading;

// FLAC (RFC 9639) has no frame length field. Walk the last frame's subframes
// to locate its footer without treating arbitrary CRC matches as audio ends.
internal sealed class FlacFrame
{
	private readonly byte[] data;
	private int bit;
	private int limit;

	private FlacFrame(byte[] data) => this.data = data;

	public static long FindEnd(AudioSource source, long start, int minFrame, int maxFrame,
		int blockSize, int channels, int depth, long samples, CancellationToken cancellation)
	{
		// STREAMINFO uses a 24-bit size. Zero means the encoder supplied no upper bound.
		if (maxFrame == 0) maxFrame = 0xffffff;
		const int trailerLimit = 2 * 1024 * 1024;
		int maxSearch = (int)Math.Min(source.Length - start, maxFrame + (samples == 0 ? 0 : trailerLimit));
		int previous = 0;
		int attempts = 0;
		while (previous < maxSearch)
		{
			cancellation.ThrowIfCancellationRequested();
			int size = Math.Min(maxSearch, Math.Max(65536, previous * 2));
			var tail = new byte[size];
			long origin = source.Length - size;
			source.Read(origin, tail, size);
			var frame = new FlacFrame(tail);
			for (int i = Math.Min(size - previous - 1, size - Math.Max(10, minFrame)); i >= 0; i--)
			{
				if (tail[i] != 0xff || (tail[i + 1] & 0xfe) != 0xf8) continue;
				if (++attempts > 4096) return -1;
				try
				{
					int end = frame.Parse(i, maxFrame, blockSize, channels, depth, samples);
					if (end < 0 || end - i < minFrame) continue;
					// With no declared sample count we cannot distinguish a missing
					// final frame from a trailer. Only accept a frame ending at EOF.
					if (end == size || (samples > 0 && size - end <= trailerLimit)) return origin + end;
				}
				catch (InvalidDataException)
				{
					// Sync patterns can also occur in the middle of a frame or a tag.
				}
			}
			previous = size;
		}
		return -1;
	}

	private int Parse(int start, int maxFrame, int blockSize, int channels, int depth, long samples)
	{
		int sizeCode = data[start + 2] >> 4;
		int rateCode = data[start + 2] & 15;
		int assignment = data[start + 3] >> 4;
		int depthCode = (data[start + 3] >> 1) & 7;
		if (sizeCode == 0 || rateCode == 15 || assignment > 10 || depthCode == 3 ||
			(data[start + 3] & 1) != 0 || (assignment < 8 ? assignment + 1 : 2) != channels) return -1;

		bit = (start + 4) * 8;
		limit = Math.Min(data.Length, start + maxFrame) * 8;
		int first = Read(8), width = 0;
		for (int mask = 128; (first & mask) != 0; mask >>= 1) width++;
		bool variable = (data[start + 1] & 1) != 0;
		if (width == 1 || width > (variable ? 7 : 6)) return -1;
		long index = width == 0 ? first : first & (127 >> width);
		for (int i = 1; i < width; i++)
		{
			if (Read(2) != 2) return -1;
			index = (index << 6) | (uint)Read(6);
		}

		int count = sizeCode switch
		{
			1 => 192,
			<= 5 => 576 << (sizeCode - 2),
			6 => Read(8) + 1,
			7 => Read(16) + 1,
			_ => 256 << (sizeCode - 8)
		};
		long offset = variable ? index : index * blockSize;
		if (count > blockSize || (samples != 0 && offset + count != samples)) return -1;
		if (rateCode >= 12) Skip(rateCode == 12 ? 8 : 16);
		Skip(8);
		if (!ValidCrc(start, 8, 0x07)) return -1;

		// A stereo difference channel needs one extra significant bit.
		for (int ch = 0; ch < channels; ch++)
		{
			bool side = assignment == 9 ? ch == 0 : (assignment == 8 || assignment == 10) && ch == 1;
			SkipSubframe(count, depth + (side ? 1 : 0));
		}
		if (Read((8 - (bit & 7)) & 7) != 0) return -1;
		Skip(16);
		return ValidCrc(start, 16, 0x8005) ? bit / 8 : -1;
	}

	private void SkipSubframe(int count, int depth)
	{
		if (Read(1) != 0) throw new InvalidDataException();
		int type = Read(6);
		if (Read(1) != 0) depth -= Unary() + 1;
		if (depth < 1) throw new InvalidDataException();
		if (type == 0 || type == 1)
		{
			Skip(type == 0 ? depth : count * depth); // Constant or verbatim.
			return;
		}

		bool linear = type >= 32;
		int order = linear ? type - 31 : type - 8;
		if (order < 0 || (!linear && order > 4) || order > count) throw new InvalidDataException();
		Skip(order * depth);
		if (linear)
		{
			int precision = Read(4) + 1;
			if (precision == 16) throw new InvalidDataException();
			Skip(5 + order * precision);
		}

		// Fixed and linear predictors both use partitioned Rice residuals.
		int parameterBits = 4 + Read(2);
		int partitions = 1 << Read(4);
		int group = count / partitions;
		if (parameterBits > 5 || count % partitions != 0 || group < order) throw new InvalidDataException();
		for (int p = 0; p < partitions; p++)
		{
			int values = p == 0 ? group - order : group;
			int parameter = Read(parameterBits);
			if (parameter == (1 << parameterBits) - 1)
				Skip(values * Read(5)); // Escape code: uncompressed residuals.
			else
				for (int i = 0; i < values; i++) { Unary(); Skip(parameter); }
		}
	}

	private void Skip(int bits)
	{
		if (bits > limit - bit) throw new InvalidDataException();
		bit += bits;
	}

	private int Read(int bits)
	{
		int value = 0, pos = bit;
		Skip(bits);
		for (; pos < bit; pos++) value = (value << 1) | ((data[pos >> 3] >> (7 - (pos & 7))) & 1);
		return value;
	}

	private int Unary()
	{
		int start = bit;
		while (bit < limit && data[bit >> 3] == 0) bit = (bit | 7) + 1;
		while (Read(1) == 0) { }
		return bit - start - 1;
	}

	private bool ValidCrc(int start, int bits, int polynomial)
	{
		int crc = 0;
		for (int i = start; i < bit / 8; i++)
		{
			crc ^= data[i] << (bits - 8);
			for (int j = 0; j < 8; j++)
				crc = (crc << 1) ^ ((crc & (1 << (bits - 1))) == 0 ? 0 : polynomial);
		}
		return (crc & ((1 << bits) - 1)) == 0;
	}
}
