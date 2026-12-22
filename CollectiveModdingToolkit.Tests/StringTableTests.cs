using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public class StringTableTests
{
	private static readonly Encoding Windows1252 = Encoding.Latin1;

	/// <summary>Builds a table. Strings are raw bytes (no terminator), in directory order.</summary>
	private static byte[] Build(StringTableKind kind, params (uint Id, byte[] Text)[] strings)
	{
		using MemoryStream data = new();
		List<(uint, uint)> directory = [];
		foreach (var (id, text) in strings)
		{
			directory.Add((id, (uint)data.Length));
			if (kind != StringTableKind.Strings) data.Write(BitConverter.GetBytes((uint)text.Length + 1));

			data.Write(text);
			data.WriteByte(0);
		}

		using MemoryStream file = new();
		file.Write(BitConverter.GetBytes((uint)strings.Length));
		file.Write(BitConverter.GetBytes((uint)data.Length));
		foreach (var (id, offset) in directory)
		{
			file.Write(BitConverter.GetBytes(id));
			file.Write(BitConverter.GetBytes(offset));
		}

		file.Write(data.ToArray());
		return file.ToArray();
	}

	private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

	private static List<StringTableIssue> Check(byte[] data, string fileName = "Mod_en.STRINGS",
		VanillaStringTables? vanilla = null, string language = "en")
	{
		StringTableName.TryParse(fileName, out var name);
		StringTableName.TryGetKind(Path.GetExtension(fileName), out var kind);
		return StringTableChecker.Check(name, kind, data, vanilla, language);
	}

	[Theory]
	[InlineData("Fallout4_en.STRINGS", "Fallout4", "en", 0)]
	[InlineData("CWPointLookoutFO4_En.DLSTRINGS", "CWPointLookoutFO4", "en", 1)]
	[InlineData("DLCCoast_ptbr.ilstrings", "DLCCoast", "ptbr", 2)]
	public void NamesParse(string file, string plugin, string language, int kind)
	{
		Assert.True(StringTableName.TryParse(file, out var name));
		Assert.Equal(new StringTableName(plugin, language, (StringTableKind)kind), name);
	}

	[Theory]
	[InlineData("Fallout4.STRINGS")]
	[InlineData("_en.STRINGS")]
	[InlineData("Fallout4_en.txt")]
	public void BadNamesDontParse(string file) => Assert.False(StringTableName.TryParse(file, out _));

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	public void ValidTableHasNoIssues(int value)
	{
		var kind = (StringTableKind)value;
		var file = Build(kind, (1, Utf8("Hello")), (5, Utf8("")), (9, Utf8("Café")));
		var table = StringTable.Parse(file, kind);
		Assert.Empty(table.Problems);
		Assert.Equal([1u, 5u, 9u], table.Entries.Select(static e => e.Id));
		Assert.Equal("Café", table.ReadString(file, table.Entries[2]));
		Assert.Empty(Check(file, $"Mod_en.{StringTableName.Extension(kind)}"));
	}

	[Fact]
	public void EmptyTableIsValid() => Assert.Empty(StringTable.Parse(new byte[8], StringTableKind.Strings).Problems);

	[Fact]
	public void SharedOffsetsAreAllowed()
	{
		var file = Build(StringTableKind.Strings, (1, Utf8("same")));
		// Add a second directory entry pointing at the same string.
		var list = file.ToList();
		list.InsertRange(16, [2, 0, 0, 0, 0, 0, 0, 0]);
		list[0] = 2;
		Assert.Empty(StringTable.Parse(list.ToArray(), StringTableKind.Strings).Problems);
	}

	[Fact]
	public void TooSmallForHeader()
	{
		var issue = Assert.Single(Check(new byte[5]));
		Assert.Equal(ProblemType.InvalidStringTable, issue.Type);
	}

	[Fact]
	public void CountLargerThanFile()
	{
		var file = Build(StringTableKind.Strings, (1, Utf8("a")));
		BinaryPrimitives.WriteUInt32LittleEndian(file, 1000);
		var issue = Assert.Single(Check(file));
		Assert.Equal(ProblemType.InvalidStringTable, issue.Type);
	}

	[Fact]
	public void DataSizeTooSmallIsReported()
	{
		var file = Build(StringTableKind.Strings, (1, Utf8("hello")));
		BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 2);
		var issue = Assert.Single(Check(file));
		Assert.Equal(ProblemType.StringTableSize, issue.Type);
		Assert.Contains("4 extra", issue.Summary);
	}

	[Fact]
	public void TruncatedFileIsReported()
	{
		var file = Build(StringTableKind.Strings, (1, Utf8("hello")), (2, Utf8("world")))[..^4];
		Assert.Contains(Check(file),
			static i => i.Type == ProblemType.StringTableSize && i.Summary.Contains("truncated"));
	}

	[Fact]
	public void CountOffByOneSuggestsWrongCount()
	{
		// Header count one too low: the data size then looks 8 bytes too large.
		var file = Build(StringTableKind.Strings, (1, Utf8("a")), (2, Utf8("b")));
		BinaryPrimitives.WriteUInt32LittleEndian(file, 1);
		var issue = Assert.Single(Check(file), static i => i.Type == ProblemType.StringTableSize);
		Assert.Contains("string count", issue.Summary);
		Assert.Contains("too low", issue.Summary);
	}

	[Fact]
	public void DuplicateIds()
	{
		var file = Build(StringTableKind.Strings, (7, Utf8("a")), (7, Utf8("b")));
		var issue = Assert.Single(Check(file));
		Assert.Equal(ProblemType.StringTableEntries, issue.Type);
		Assert.Contains("0x00000007", issue.Items![0]);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(2)]
	public void OffsetOutsideData(int value)
	{
		var kind = (StringTableKind)value;
		var file = Build(kind, (1, Utf8("abc")));
		BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), 9999);
		var issue = Assert.Single(Check(file, $"Mod_en.{StringTableName.Extension(kind)}"));
		Assert.Equal(ProblemType.StringTableEntries, issue.Type);
		Assert.Contains("outside", issue.Items![0]);
	}

	[Fact]
	public void MissingTerminatorInStrings()
	{
		var file = Build(StringTableKind.Strings, (1, Utf8("abc")));
		file[^1] = (byte)'x';
		var issue = Assert.Single(Check(file));
		Assert.Contains("null terminator", issue.Items![0]);
	}

	[Fact]
	public void LengthPrefixTooLong()
	{
		var file = Build(StringTableKind.DlStrings, (1, Utf8("abc")));
		BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), 500);
		var issue = Assert.Single(Check(file, "Mod_en.DLSTRINGS"));
		Assert.Equal(ProblemType.StringTableEntries, issue.Type);
		Assert.Contains("runs past", issue.Items![0]);
	}

	[Fact]
	public void LengthPrefixLongerThanString()
	{
		// Two strings, but the first claims to cover both.
		var file = Build(StringTableKind.IlStrings, (1, Utf8("ab")), (2, Utf8("cd")));
		BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(24), 7);
		var issue = Assert.Single(Check(file, "Mod_en.ILSTRINGS"));
		Assert.Contains("length is 7", issue.Items![0]);
	}

	[Fact]
	public void LengthPrefixMissingTerminator()
	{
		var file = Build(StringTableKind.DlStrings, (1, Utf8("abc")));
		BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), 3);
		file[^1] = (byte)'x';
		var issue = Assert.Single(Check(file, "Mod_en.DLSTRINGS"));
		Assert.Contains("null terminator", issue.Items![0]);
	}

	[Fact]
	public void ZeroLength()
	{
		var file = Build(StringTableKind.DlStrings, (1, Utf8("abc")));
		BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), 0);
		Assert.Contains("length is 0", Assert.Single(Check(file, "Mod_en.DLSTRINGS")).Items![0]);
	}

	[Fact]
	public void WesternLegacyOnlyIsFine() =>
		Assert.Empty(Check(Build(StringTableKind.Strings, (1, Windows1252.GetBytes("Touché")))));

	[Fact]
	public void MixedEncodingsInWesternFile()
	{
		var file = Build(StringTableKind.Strings, (1, Windows1252.GetBytes("Touché")), (2, Utf8("Café")));
		var issue = Assert.Single(Check(file));
		Assert.Equal(ProblemType.StringTableEncoding, issue.Type);
		Assert.Equal(Severity.Low, issue.Severity);
		Assert.Contains("mixes", issue.Summary);
	}

	[Theory]
	[InlineData("Mod_ru.STRINGS")]
	[InlineData("Mod_ja.STRINGS")]
	[InlineData("Mod_pl.STRINGS")]
	[InlineData("Mod_cn.STRINGS")]
	public void LegacyInNonWesternFile(string fileName)
	{
		var file = Build(StringTableKind.Strings, (1, Windows1252.GetBytes("ąę\u00e9")));
		var issue = Assert.Single(Check(file, fileName));
		Assert.Equal(ProblemType.StringTableEncoding, issue.Type);
		Assert.Equal(Severity.Medium, issue.Severity);
	}

	[Fact]
	public void EnglishCopyInNonWesternFileIsNotAnEncodingError()
	{
		var file = Build(StringTableKind.Strings, (1, Windows1252.GetBytes("Touché")));
		StringTableName.TryParse("Mod_ru.STRINGS", out var name);
		var issue = Assert.Single(StringTableChecker.Check(name, StringTableKind.Strings, file, null, "ru", true));
		Assert.Equal(ProblemType.StringTableCopy, issue.Type);
		Assert.Equal(Severity.NoImpact, issue.Severity);
	}

	[Fact]
	public void UnknownLanguageIsNotJudgedByEncoding() =>
		Assert.Empty(Check(Build(StringTableKind.Strings, (1, Windows1252.GetBytes("é"))), "Mod_xx.STRINGS"));

	[Fact]
	public void ByteOrderMark()
	{
		var file = Build(StringTableKind.Strings, (1, [0xEF, 0xBB, 0xBF, (byte)'a']));
		Assert.Contains("byte order mark", Assert.Single(Check(file)).Summary);
	}

	[Fact]
	public void ReplacementCharacter()
	{
		var file = Build(StringTableKind.Strings, (1, Utf8("W\uFFFDlcome")));
		var issue = Assert.Single(Check(file));
		Assert.Equal(Severity.Medium, issue.Severity);
		Assert.Contains("replacement character", issue.Summary);
	}

	[Theory]
	[InlineData("CafÃ© au lait, naïve")]
	[InlineData("Itâ€™s a trap, isn't it")]
	[InlineData("ÐŸÑ€Ð¸Ð²ÐµÑ‚")]
	public void DoubleEncoded(string text) =>
		Assert.Contains("double-encoded",
			Assert.Single(Check(Build(StringTableKind.Strings, (1, Utf8(text))), "Mod_fr.STRINGS")).Summary);

	[Theory]
	[InlineData("Café au lait Ñandú Ångström")]
	[InlineData("Привет, мир")]
	[InlineData("Vous êtes Ãs")] // single odd letter isn't followed by a continuation
	public void RealTextIsNotDoubleEncoded(string text) =>
		Assert.Empty(Check(Build(StringTableKind.Strings, (1, Utf8(text))), "Mod_fr.STRINGS"));

	// --- Comparison with the game's tables ---

	private static VanillaStringTables Vanilla(int replacement = 0, params uint[] ids) =>
		new(new StringTableManifest("fallout4", "1.0.0.0", StringTableIds.Name,
			new Dictionary<string, StringTableManifestSet> { ["a"] = new(ids.Length, StringTableIds.Encode(ids)) },
			new Dictionary<string, StringTableManifestFile>
				{ ["mod_en.strings"] = new(ids.Length, 0, "a", replacement) }));

	[Fact]
	public void MatchingTableHasNoMismatch() =>
		Assert.Empty(Check(Build(StringTableKind.Strings, (1, Utf8("a")), (2, Utf8("b"))),
			vanilla: Vanilla(0, 1, 2)));

	[Fact]
	public void MissingIdsInActiveLanguageAreMedium()
	{
		var issue = Assert.Single(Check(Build(StringTableKind.Strings, (1, Utf8("a"))), vanilla: Vanilla(0, 1, 2, 3)));
		Assert.Equal(ProblemType.StringTableMismatch, issue.Type);
		Assert.Equal(Severity.Medium, issue.Severity);
		Assert.Equal(["Missing  0x00000002", "Missing  0x00000003"], issue.Items);
	}

	[Fact]
	public void MissingIdsInOtherLanguageAreLow()
	{
		var issue = Assert.Single(Check(Build(StringTableKind.Strings, (1, Utf8("a"))), vanilla: Vanilla(0, 1, 2),
			language: "de"));
		Assert.Equal(Severity.Low, issue.Severity);
	}

	[Fact]
	public void ExtraIdsOnlyAreInformational()
	{
		var issue = Assert.Single(Check(Build(StringTableKind.Strings, (1, Utf8("a")), (2, Utf8("b"))),
			vanilla: Vanilla(0, 1)));
		Assert.Equal(Severity.NoImpact, issue.Severity);
		Assert.Equal(["Extra    0x00000002"], issue.Items);
	}

	[Fact]
	public void VanillaReplacementCharactersAreNotCounted() =>
		Assert.Empty(Check(Build(StringTableKind.Strings, (1, Utf8("a\uFFFD"))), vanilla: Vanilla(1, 1)));

	[Fact]
	public void FilesThatDontReplaceAGameTableAreNotCompared() =>
		Assert.Empty(Check(Build(StringTableKind.Strings, (1, Utf8("a"))), "Other_en.STRINGS",
			Vanilla(0, 1, 2, 3)));

	[Fact]
	public void IdCodecRoundTrips()
	{
		uint[] ids = [0, 1, 2, 127, 128, 300, 0x7FFFFFF, 0xFFFFFFFE, 0xFFFFFFFF];
		Assert.Equal(ids, StringTableIds.Decode(StringTableIds.Encode(ids.Reverse())));
		Assert.Empty(StringTableIds.Decode(StringTableIds.Encode([])));
		Assert.Throws<InvalidDataException>(static () => StringTableIds.Decode("not base64!"));
	}

	// --- The shipped list of the game's tables ---

	private static StringTableManifest LoadShippedManifest() =>
		JsonSerializer.Deserialize(
			File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "Strings", "fallout4.json")),
			AppJsonContext.Default.StringTableManifest)!;

	[Fact]
	public void ShippedManifestIsConsistent()
	{
		var manifest = LoadShippedManifest();
		Assert.Equal("fallout4", manifest.Game);
		Assert.Equal(StringTableIds.Name, manifest.IdEncoding);
		Assert.Contains("fallout4_en.strings", manifest.Files.Keys);
		foreach (var (key, file) in manifest.Files)
		{
			Assert.True(StringTableName.TryParse(key, out _), key);
			var set = manifest.Sets[file.Set];
			Assert.Equal(file.Count, set.Count);
			Assert.Equal(set.Count, StringTableIds.Decode(set.Ids).Length);
		}
	}

	[RequiresFallout4]
	public void GameTablesMatchTheShippedList()
	{
		var install = InstallFinder.FindPath(GameProfileTests.LoadFallout4())!;
		var vanilla = new VanillaStringTables(LoadShippedManifest());
		var archive = Path.Combine(install, "Data", "Fallout4 - Interface.ba2");
		var checkedCount = 0;
		foreach (var entry in Ba2Reader.Read(archive).Where(static e =>
			         e.Path.StartsWith("strings", StringComparison.OrdinalIgnoreCase)))
		{
			var data = Ba2Reader.ReadStart(archive, entry, (int)entry.UnpackedSize);
			var issues = Check(data, Path.GetFileName(entry.Path), vanilla);
			// The base game's text may be Windows-1252 and so on, but never structurally broken or different.
			Assert.DoesNotContain(issues, static i => i.Type != ProblemType.StringTableEncoding);
			checkedCount++;
		}

		Assert.Equal(33, checkedCount);
	}
}
