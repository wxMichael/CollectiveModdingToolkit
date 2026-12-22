/*
 *
 * Collective Modding Toolkit
 * Copyright (C) 2024, 2025, 2026  wxMichael
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, see <https://www.gnu.org/licenses/>.
 *
 */

// This file has no dependencies on the rest of the app so DeltaTool-style tools can link it directly.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using System.Text.Unicode;

namespace CollectiveModdingToolkit.Models.FileTypes;

/// <summary>The three string table file types. All share one layout; only the string data differs.</summary>
internal enum StringTableKind
{
	/// <summary>.STRINGS: plain null-terminated strings, e.g. names.</summary>
	Strings,

	/// <summary>.DLSTRINGS: length-prefixed strings, e.g. books and notes.</summary>
	DlStrings,

	/// <summary>.ILSTRINGS: length-prefixed strings, e.g. subtitles.</summary>
	IlStrings,
}

/// <summary>
///     The parts of a string table's file name; <c>Plugin_Language.EXT</c>, e.g. <c>Fallout4_en.STRINGS</c>.
/// </summary>
internal readonly record struct StringTableName(string Plugin, string Language, StringTableKind Kind)
{
	/// <summary>Language suffixes Fallout 4 ships. Mods may name others, which are then not checked by language.</summary>
	public static readonly IReadOnlySet<string> KnownLanguages = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"cn", "de", "en", "es", "esmx", "fr", "it", "ja", "pl", "ptbr", "ru",
	};

	/// <summary>Languages whose vanilla text is written in Windows-1252, and which can fall back to it.</summary>
	private static readonly HashSet<string> WesternLanguages =
	[
		with(StringComparer.OrdinalIgnoreCase),
		"de", "en", "es", "esmx", "fr", "it", "ptbr",
	];

	public bool HasLengthPrefix => Kind != StringTableKind.Strings;

	/// <summary>True for languages Windows-1252 can write: Latin-script ones.</summary>
	public bool IsWestern => WesternLanguages.Contains(Language);

	public bool IsKnownLanguage => KnownLanguages.Contains(Language);

	/// <summary>Lowercase file name, the key used for the vanilla table manifest.</summary>
	public string Key => $"{Plugin}_{Language}.{Extension(Kind)}".ToLowerInvariant();

	public static string Extension(StringTableKind kind) => kind switch
	{
		StringTableKind.DlStrings => "dlstrings",
		StringTableKind.IlStrings => "ilstrings",
		_ => "strings",
	};

	public static bool TryGetKind(string extension, out StringTableKind kind)
	{
		extension = extension.TrimStart('.');
		if (extension.Equals("strings", StringComparison.OrdinalIgnoreCase))
		{
			kind = StringTableKind.Strings;
			return true;
		}

		if (extension.Equals("dlstrings", StringComparison.OrdinalIgnoreCase))
		{
			kind = StringTableKind.DlStrings;
			return true;
		}

		if (extension.Equals("ilstrings", StringComparison.OrdinalIgnoreCase))
		{
			kind = StringTableKind.IlStrings;
			return true;
		}

		kind = default;
		return false;
	}

	/// <summary>Reads <c>Plugin_Language.EXT</c>. The language is lowercased.</summary>
	public static bool TryParse(string fileName, out StringTableName name)
	{
		name = default;
		var dot = fileName.LastIndexOf('.');
		if (dot < 0 || !TryGetKind(fileName[(dot + 1)..], out var kind)) return false;

		var stem = fileName[..dot];
		var underscore = stem.LastIndexOf('_');
		if (underscore <= 0 || underscore == stem.Length - 1) return false;

		name = new StringTableName(stem[..underscore], stem[(underscore + 1)..].ToLowerInvariant(), kind);
		return true;
	}
}

internal enum StringTableProblemKind
{
	/// <summary>Too short to hold the 8-byte header.</summary>
	TooSmall,

	/// <summary>The header's string count needs more directory than the file has.</summary>
	DirectoryTruncated,

	/// <summary>The header's data size isn't the size of what follows the directory.</summary>
	DataSize,

	/// <summary>A string ID appears more than once.</summary>
	DuplicateId,

	/// <summary>An entry's offset is outside the string data.</summary>
	OffsetOutOfRange,

	/// <summary>A string has no null terminator.</summary>
	MissingTerminator,

	/// <summary>A length prefix says the string runs past the end of the data.</summary>
	LengthOverrun,

	/// <summary>A length prefix doesn't match where the string actually ends.</summary>
	LengthMismatch,
}

/// <summary>One kind of structural problem in a table, with sample lines for the entries it applies to.</summary>
/// <param name="Kind">What's wrong.</param>
/// <param name="Message">Plain-text description, including any numbers.</param>
/// <param name="Count">How many entries are affected, or 1 for a problem with the file as a whole.</param>
/// <param name="Samples">Up to <see cref="StringTable.MaxSamples" /> lines describing affected entries.</param>
internal sealed record StringTableProblem(
	StringTableProblemKind Kind,
	string Message,
	int Count,
	IReadOnlyList<string> Samples);

/// <summary>A count of strings with some property, and a few examples.</summary>
internal sealed class StringTally
{
	private readonly List<string> _samples = [];

	public int Count { get; private set; }
	public IReadOnlyList<string> Samples => _samples;

	public void Add(string sample)
	{
		Count++;
		if (_samples.Count < StringTable.MaxSamples) _samples.Add(sample);
	}
}

/// <summary>What the strings' bytes look like. Fallout 4 reads each string as UTF-8, else a legacy code page.</summary>
internal sealed class StringTableEncoding
{
	/// <summary>Strings with non-ASCII characters that are valid UTF-8.</summary>
	public int Utf8 { get; internal set; }

	/// <summary>Strings that aren't valid UTF-8 (ANSI, e.g. Windows-1252).</summary>
	public StringTally Legacy { get; } = new();

	/// <summary>Strings starting with a UTF-8 byte order mark.</summary>
	public StringTally ByteOrderMark { get; } = new();

	/// <summary>Valid UTF-8 strings containing U+FFFD, the mark of text lost in an earlier bad conversion.</summary>
	public StringTally Replacement { get; } = new();

	/// <summary>Valid UTF-8 strings that look like UTF-8 text re-encoded as if it were ANSI (e.g. "Ã©" for "é").</summary>
	public StringTally DoubleEncoded { get; } = new();
}

/// <summary>
///     A parsed Fallout 4 string table (.STRINGS, .DLSTRINGS, .ILSTRINGS). Parsing never throws on bad data;
///     everything wrong is listed in <see cref="Problems" />.
/// </summary>
/// <remarks>
///     Layout: uint32 count, uint32 data size, then <c>count</c> directory entries (uint32 ID, uint32 offset into
///     the data), then the data. In .STRINGS each string is null-terminated. In .DLSTRINGS and .ILSTRINGS each is a
///     uint32 length (including the terminator) and then that many bytes, the last being the null.
///     Directory entries needn't be in order and several IDs may share an offset.
/// </remarks>
internal sealed class StringTable
{
	/// <summary>Most sample lines kept per kind of problem.</summary>
	public const int MaxSamples = 100;

	/// <summary>Size of the count + data size header.</summary>
	private const int HeaderSize = 8;

	private const int EntrySize = 8;

	private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

	private StringTable(StringTableKind kind, long fileLength)
	{
		Kind = kind;
		FileLength = fileLength;
	}

	private StringTableKind Kind { get; }
	public long FileLength { get; }

	/// <summary>Number of strings the header claims.</summary>
	private uint DeclaredCount { get; set; }

	/// <summary>Size of the string data the header claims.</summary>
	public uint DeclaredDataSize { get; private set; }

	/// <summary>Bytes in the file after the header and directory. Meaningful only if the directory fits.</summary>
	public long ActualDataSize { get; private set; }

	/// <summary>Every directory entry, in file order. Empty if the header or directory couldn't be read.</summary>
	public IReadOnlyList<StringTableEntry> Entries { get; private set; } = [];

	public List<StringTableProblem> Problems { get; } = [];

	public StringTableEncoding Encoding { get; } = new();

	/// <summary>Whether the directory was read, so <see cref="Entries" /> can be trusted.</summary>
	public bool HasDirectory { get; private set; }

	/// <summary>Number of different string offsets, i.e. distinct stored strings.</summary>
	public int DistinctStrings { get; private set; }

	/// <summary>Reads a table and checks its structure and the encoding of its strings.</summary>
	public static StringTable Parse(ReadOnlySpan<byte> file, StringTableKind kind)
	{
		var table = new StringTable(kind, file.Length);
		if (file.Length < HeaderSize)
		{
			table.Problems.Add(new StringTableProblem(StringTableProblemKind.TooSmall,
				$"The file is {file.Length} byte{(file.Length == 1 ? string.Empty : "s")}, too small for the {HeaderSize}-byte header.",
				1, []));
			return table;
		}

		var count = BinaryPrimitives.ReadUInt32LittleEndian(file);
		var declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(file[4..]);
		table.DeclaredCount = count;
		table.DeclaredDataSize = declaredSize;

		var directoryEnd = HeaderSize + (long)count * EntrySize;
		if (directoryEnd > file.Length)
		{
			var fits = (file.Length - HeaderSize) / EntrySize;
			table.Problems.Add(new StringTableProblem(StringTableProblemKind.DirectoryTruncated,
				$"The header says there are {count:N0} strings, which need {directoryEnd - HeaderSize:N0} bytes of directory, "
				+ $"but the file only has room for {fits:N0} entries after the header.", 1, []));
			return table;
		}

		var data = file[(int)directoryEnd..];
		table.ActualDataSize = data.Length;
		table.HasDirectory = true;

		if (declaredSize != data.Length) table.Problems.Add(DescribeSizeMismatch(count, declaredSize, data.Length));

		var entries = new StringTableEntry[count];
		for (var i = 0; i < entries.Length; i++)
		{
			var at = HeaderSize + i * EntrySize;
			entries[i] = new StringTableEntry(BinaryPrimitives.ReadUInt32LittleEndian(file[at..]),
				BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4)..]));
		}

		table.Entries = entries;
		table.ReadStrings(data);
		return table;
	}

	private static StringTableProblem DescribeSizeMismatch(uint count, uint declared, long actual)
	{
		var message =
			new StringBuilder(
				$"The header says the string data is {declared:N0} bytes, but {actual:N0} bytes follow the directory");
		var difference = actual - declared;
		if (difference > 0)
			message.Append($" ({difference:N0} extra).");
		else
			message.Append($" ({-difference:N0} missing, so the file is probably truncated).");

		// Each unlisted directory entry takes 8 bytes of what would otherwise be data, so a gap that's a multiple of 8
		// is often just a wrong count.
		if (difference != 0 && Math.Abs(difference) % EntrySize == 0)
		{
			var entries = Math.Abs(difference) / EntrySize;
			message.Append(difference > 0
				? $" That's exactly {entries:N0} directory entr{(entries == 1 ? "y" : "ies")}, so the header's string count ({count:N0}) is probably too low."
				: $" That's exactly {entries:N0} directory entr{(entries == 1 ? "y" : "ies")}, so the header's string count ({count:N0}) is probably too high.");
		}

		return new StringTableProblem(StringTableProblemKind.DataSize, message.ToString(), 1, []);
	}

	private void ReadStrings(ReadOnlySpan<byte> data)
	{
		var prefixed = Kind != StringTableKind.Strings;
		HashSet<uint> ids = new(Entries.Count);
		HashSet<uint> offsets = new(Entries.Count);
		StringTally duplicates = new(), badOffsets = new(), noTerminator = new(), overruns = new(), mismatches = new();

		foreach (var entry in Entries)
		{
			if (!ids.Add(entry.Id)) duplicates.Add($"ID 0x{entry.Id:X8} is listed more than once");

			// Strings shared by several IDs only need checking once.
			var first = offsets.Add(entry.Offset);
			var id = entry.Id;
			var offset = entry.Offset;
			var headSize = prefixed ? 4 : 0;
			if (offset > data.Length - headSize || (!prefixed && offset >= data.Length))
			{
				if (first)
					badOffsets.Add(
						$"ID 0x{id:X8}: offset {offset:N0} is outside the {data.Length:N0} bytes of string data");

				continue;
			}

			ReadOnlySpan<byte> text;
			if (prefixed)
			{
				var length = BinaryPrimitives.ReadUInt32LittleEndian(data[(int)offset..]);
				var body = data[(int)(offset + 4)..];
				if (length > body.Length)
				{
					if (first)
						overruns.Add(
							$"ID 0x{id:X8}: length {length:N0} runs past the end of the data ({body.Length:N0} bytes remain)");

					continue;
				}

				if (length == 0)
				{
					if (first) mismatches.Add($"ID 0x{id:X8}: length is 0, but it must include the null terminator");

					continue;
				}

				var stored = body[..(int)length];
				var nul = stored.IndexOf((byte)0);
				if (nul < 0)
				{
					if (first)
						noTerminator.Add(
							$"ID 0x{id:X8}: the {length:N0} bytes the length covers have no null terminator");

					continue;
				}

				if (nul != stored.Length - 1)
				{
					if (first)
						mismatches.Add(
							$"ID 0x{id:X8}: length is {length:N0}, but the string ends after {nul + 1:N0} bytes (including the null)");

					continue;
				}

				text = stored[..nul];
			}
			else
			{
				var rest = data[(int)offset..];
				var nul = rest.IndexOf((byte)0);
				if (nul < 0)
				{
					if (first)
						noTerminator.Add($"ID 0x{id:X8}: no null terminator before the end of the data");

					continue;
				}

				text = rest[..nul];
			}

			if (first) CheckEncoding(id, text);
		}

		DistinctStrings = offsets.Count;
		AddProblem(StringTableProblemKind.DuplicateId, "strings share an ID with another string", duplicates);
		AddProblem(StringTableProblemKind.OffsetOutOfRange, "strings have an offset outside the string data",
			badOffsets);
		AddProblem(StringTableProblemKind.MissingTerminator, "strings have no null terminator", noTerminator);
		AddProblem(StringTableProblemKind.LengthOverrun, "strings have a length that runs past the end of the data",
			overruns);
		AddProblem(StringTableProblemKind.LengthMismatch, "strings have a length that doesn't match the string",
			mismatches);
	}

	private void AddProblem(StringTableProblemKind kind, string what, StringTally tally)
	{
		if (tally.Count > 0)
			Problems.Add(new StringTableProblem(kind, $"{tally.Count:N0} {what}.", tally.Count, tally.Samples));
	}

	private void CheckEncoding(uint id, ReadOnlySpan<byte> text)
	{
		if (Ascii.IsValid(text)) return;

		var hasBom = text.StartsWith(Utf8Bom);
		if (!Utf8.IsValid(text))
		{
			Encoding.Legacy.Add(Describe(id, text));
			if (hasBom) Encoding.ByteOrderMark.Add(Describe(id, text));
			return;
		}

		Encoding.Utf8++;
		if (hasBom) Encoding.ByteOrderMark.Add(Describe(id, text));

		var decoded = System.Text.Encoding.UTF8.GetString(text);
		if (decoded.Contains('\uFFFD'))
			Encoding.Replacement.Add(Describe(id, text));
		else if (!HasControlCharacters(decoded) && LooksDoubleEncoded(decoded))
			// Binary garbage (the base game has a little) isn't mojibake, however it decodes.
			Encoding.DoubleEncoded.Add(Describe(id, text));
	}

	/// <summary>A sample line: the ID and the start of the text, with anything undisplayable shown as �.</summary>
	private static string Describe(uint id, ReadOnlySpan<byte> text)
	{
		const int Limit = 60;
		var preview = System.Text.Encoding.UTF8.GetString(text[..Math.Min(text.Length, Limit * 3)]);
		if (preview.Length > Limit) preview = preview[..Limit] + "…";
		return $"ID 0x{id:X8}: {preview.Replace("\r", "\\r").Replace("\n", "\\n")}";
	}

	/// <summary>
	///     True for text with UTF-8 bytes that were decoded as Windows-1252 and encoded as UTF-8 again, which turns
	///     "é" into "Ã©", "—" into "â€”" and Cyrillic into "Ð¿...".
	/// </summary>
	internal static bool LooksDoubleEncoded(ReadOnlySpan<char> text)
	{
		int western = 0, cyrillic = 0, nonAscii = 0, plain = 0;
		for (var i = 0; i < text.Length; i++)
		{
			var c = text[i];
			if (c >= '\u0080') nonAscii++;
			else if (char.IsAsciiLetter(c) || c == ' ') plain++;

			if (i + 1 >= text.Length) continue;

			var next = text[i + 1];
			if ((c is 'Ã' && IsWindows1252Continuation(next)) ||
			    (c is 'Â' && next >= '\u00A0' && IsWindows1252Continuation(next)) ||
			    (c is 'â' && next == '€'))
				western++;
			else if (c is 'Ð' or 'Ñ' && IsWindows1252Continuation(next)) cyrillic++;
		}

		// Latin text with a few mangled letters is mostly plain. Mangled Cyrillic is almost all pairs. Random binary
		// that happens to be valid UTF-8 (the base game has some) is neither.
		return (western > 0 && plain * 10 >= text.Length * 6) || (cyrillic > 0 && cyrillic * 2 * 10 >= nonAscii * 8);
	}

	private static bool HasControlCharacters(ReadOnlySpan<char> text)
	{
		foreach (var c in text)
			if (c < ' ' && c is not ('\t' or '\r' or '\n'))
				return true;

		return false;
	}

	/// <summary>Whether a character is what Windows-1252 shows for a UTF-8 continuation byte (0x80-0xBF).</summary>
	private static bool IsWindows1252Continuation(char c) =>
		c is >= '\u0080' and <= '\u00BF' || "€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ".Contains(c, StringComparison.Ordinal);

	/// <summary>
	///     Reads the text of one entry, as the game would: UTF-8 if valid, else Windows-1252.
	/// </summary>
	/// <param name="file">The same bytes <see cref="Parse" /> was given.</param>
	/// <param name="entry">An entry of <see cref="Entries" />.</param>
	/// <returns>The string, or null if the entry is invalid.</returns>
	public string? ReadString(ReadOnlySpan<byte> file, StringTableEntry entry)
	{
		if (!HasDirectory) return null;

		var data = file[(int)(HeaderSize + DeclaredCount * (long)EntrySize)..];
		var offset = (long)entry.Offset;
		ReadOnlySpan<byte> text;
		if (Kind == StringTableKind.Strings)
		{
			if (offset >= data.Length) return null;

			var rest = data[(int)offset..];
			var nul = rest.IndexOf((byte)0);
			if (nul < 0) return null;

			text = rest[..nul];
		}
		else
		{
			if (offset + 4 > data.Length) return null;

			var length = BinaryPrimitives.ReadUInt32LittleEndian(data[(int)offset..]);
			if (length == 0 || offset + 4 + length > data.Length) return null;

			text = data.Slice((int)offset + 4, (int)length - 1);
		}

		return Utf8.IsValid(text)
			? System.Text.Encoding.UTF8.GetString(text)
			: System.Text.Encoding.Latin1.GetString(text);
	}
}

/// <summary>One directory entry: the ID mods refer to the string by, and where its data is.</summary>
internal readonly record struct StringTableEntry(uint Id, uint Offset);
