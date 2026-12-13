using System;
using System.IO;
using System.Text;

internal static class InfraDll
{
	internal const string FileName = "infra.dll";
	internal const string Missing = "需要从酷狗目录里复制infra.dll才能正常使用";
	private const string Invalid = "infra.dll 文件无效或已损坏，请从酷狗目录重新复制";
	private const string WrongPlatform = "infra.dll 位数不匹配，请使用酷狗的 32 位版本";
	private const string Incompatible = "infra.dll 缺少必要接口，请更换兼容的 32 位版本";

	// These are the names the bundled x86 helper looks up with GetProcAddress.
	private static readonly string[] RequiredExports =
	{
		"sqlite3_open_v2", "sqlite3_key", "sqlite3_prepare_v2", "sqlite3_step",
		"sqlite3_column_text", "sqlite3_close_v2", "sqlite3_finalize"
	};

	// Inspect the PE file without loading it into the GUI or executing its initialization code.
	internal static string Check(string path)
	{
		try
		{
			using var file = File.OpenRead(path);
			using var reader = new BinaryReader(file);
			return Inspect(reader);
		}
		catch (FileNotFoundException) { return Missing; }
		catch (DirectoryNotFoundException) { return Missing; }
		catch (EndOfStreamException) { return Invalid; }
		catch (InvalidDataException) { return Invalid; }
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
		{
			return "无法读取 infra.dll，请检查文件权限或占用情况";
		}
	}

	private static string Inspect(BinaryReader reader)
	{
		Stream file = reader.BaseStream;
		uint Dword(long position)
		{
			file.Position = position;
			return reader.ReadUInt32();
		}

		if (reader.ReadUInt16() != 0x5a4d) return Invalid; // MZ
		long pe = Dword(0x3c);
		if (pe < 64 || pe > file.Length - 24 || Dword(pe) != 0x4550) return Invalid;
		int machine = reader.ReadUInt16();
		int count = reader.ReadUInt16();
		file.Position = pe + 20;
		int optionalSize = reader.ReadUInt16();
		int flags = reader.ReadUInt16();
		int magic = reader.ReadUInt16();
		if ((flags & 0x2000) == 0 || count < 1 || count > 96 || optionalSize < 104) return Invalid;
		if (machine != 0x14c || magic == 0x20b) return WrongPlatform;
		if (magic != 0x10b) return Invalid;

		long optional = pe + 24;
		long sections = optional + optionalSize;
		if (sections + 40 * count > file.Length) return Invalid;
		var addresses = new uint[count];
		var offsets = new uint[count];
		var sizes = new uint[count];
		for (int i = 0; i < count; i++)
		{
			addresses[i] = Dword(sections + 40 * i + 12);
			sizes[i] = reader.ReadUInt32();
			offsets[i] = reader.ReadUInt32();
			if ((long)offsets[i] + sizes[i] > file.Length) return Invalid;
		}

		// PE directory entries contain relative virtual addresses, not file positions.
		long FileOffset(uint address, long bytes)
		{
			for (int i = 0; i < count; i++)
			{
				long relative = (long)address - addresses[i];
				if (relative >= 0 && relative + bytes <= sizes[i]) return offsets[i] + relative;
			}
			throw new InvalidDataException();
		}

		uint exportAddress = Dword(optional + 96);
		if (Dword(optional + 92) == 0 || exportAddress == 0) return Incompatible;
		long exports = FileOffset(exportAddress, 40);
		uint names = Dword(exports + 24);
		if (names < RequiredExports.Length) return Incompatible;
		long table = FileOffset(Dword(exports + 32), 4L * names);
		// The export name table is sorted. Bound the work even for large DLLs.
		foreach (string required in RequiredExports)
		{
			long low = 0, high = names;
			while (low < high)
			{
				long mid = low + (high - low) / 2;
				file.Position = FileOffset(Dword(table + mid * 4), 1);
				byte[] bytes = reader.ReadBytes(required.Length + 1);
				int end = Array.IndexOf(bytes, (byte)0);
				string name = Encoding.ASCII.GetString(bytes, 0, end < 0 ? bytes.Length : end);
				int comparison = string.CompareOrdinal(name, required);
				if (comparison == 0 && end >= 0) break;
				if (comparison < 0) low = mid + 1;
				else high = mid;
			}
			if (low >= high) return Incompatible;
		}
		return null;
	}
}
