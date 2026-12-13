using System;
using System.IO;
using System.Threading;
using KgmTool;

// The caller owns the stream. Reads and retries use absolute offsets into the audio payload.
internal sealed class AudioSource
{
	private readonly Stream stream;
	private readonly KgmCodec codec;
	private readonly long payloadOffset;
	public long Length { get; private set; }

	public AudioSource(Stream stream)
	{
		this.stream = stream;
		Length = stream.Length;
	}

	public AudioSource(Stream stream, bool vpr) : this(stream)
	{
		var header = new byte[KgmCodec.MinimumHeaderLength];
		if (Length < header.Length) throw new InvalidDataException("文件太小，不是有效的 KGM / KGMA / VPR 文件");
		Read(0, header, header.Length);
		codec = new KgmCodec();
		payloadOffset = codec.PreDec(header, vpr, Length);
		Length -= payloadOffset;
	}

	// Only restrict the copy range. The original file is opened read-only.
	public void LimitLength(long audioEnd)
	{
		if (audioEnd <= 0 || audioEnd > Length) throw new ArgumentOutOfRangeException(nameof(audioEnd));
		Length = audioEnd;
	}

	public void Read(long position, byte[] buffer, int count)
	{
		long offset = payloadOffset + position;
		if (stream.Position != offset) stream.Position = offset;
		for (int i = 0; i < count;)
		{
			int read = stream.Read(buffer, i, count - i);
			if (read == 0) throw new EndOfStreamException("文件读取中断，音频数据不完整");
			i += read;
		}
		codec?.Decrypt(buffer, 0, count, position);
	}

	public void CopyTo(Stream output, CancellationToken cancellation)
	{
		var buffer = new byte[64 * 1024];
		for (long position = 0; position < Length;)
		{
			cancellation.ThrowIfCancellationRequested();
			int count = (int)Math.Min(buffer.Length, Length - position);
			Read(position, buffer, count);
			output.Write(buffer, 0, count);
			position += count;
		}
		cancellation.ThrowIfCancellationRequested();
	}
}
