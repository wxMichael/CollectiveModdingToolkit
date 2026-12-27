using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public class MainMenuSwfTests
{
	/// <summary>A SWF with nothing but a SymbolClass tag naming the given library items.</summary>
	private static byte[] Build(bool compressed, params string[] items)
	{
		using MemoryStream tag = new();
		tag.Write(BitConverter.GetBytes((ushort)items.Length));
		foreach (var (index, item) in items.Index())
		{
			tag.Write(BitConverter.GetBytes((ushort)index));
			tag.Write(Encoding.UTF8.GetBytes($"MainMenu_fla.{item}\0"));
		}

		using MemoryStream body = new();
		body.Write([0, 0, 30, 1, 0]); // Empty stage RECT, frame rate and count.
		body.Write(BitConverter.GetBytes((ushort)((76 << 6) | 0x3F)));
		body.Write(BitConverter.GetBytes((int)tag.Length));
		body.Write(tag.ToArray());
		body.Write([0, 0]); // End tag.

		using MemoryStream file = new();
		file.Write(Encoding.ASCII.GetBytes(compressed ? "CWS" : "FWS"));
		file.WriteByte(15);
		file.Write(BitConverter.GetBytes((uint)(body.Length + 8)));
		if (compressed)
		{
			using ZLibStream zlib = new(file, CompressionMode.Compress, true);
			zlib.Write(body.ToArray());
		}
		else
		{
			file.Write(body.ToArray());
		}

		return file.ToArray();
	}

	[Theory]
	[InlineData("PreOldGen", "MainListPanel_43", "BSButtonHint_IconHolder_51")]
	[InlineData("PreOldGen", "MainListPanel_44", "BSButtonHint_IconHolder_52")]
	[InlineData("OldGen", "MainListPanel_45", "BSButtonHint_IconHolder_53")]
	[InlineData("NextGen", "MainListPanel_49", "BSButtonHint_IconHolder_57", "InstalledContentPanel_mc_30")]
	[InlineData("Anniversary", "MainListPanel_49", "InstalledContentPanel_mc_30", "Upsell_53")]
	[InlineData("Anniversary", "MainListPanel_49", "InstalledContentPanel_mc_30", "BSButtonHint_IconHolder_56")]
	[InlineData("Unknown", "MainListPanel_99")]
	public void IdentifiesBuildBySymbols(string expected, params string[] items)
	{
		Assert.Equal(expected, MainMenuSwf.Identify(Build(false, items)).ToString());
		Assert.Equal(expected, MainMenuSwf.Identify(Build(true, items)).ToString());
	}

	[Fact]
	public void DamagedFilesAreUnknown()
	{
		var good = Build(true, "MainListPanel_45");

		Assert.Equal(MainMenuBuild.Unknown, MainMenuSwf.Identify([]));
		Assert.Equal(MainMenuBuild.Unknown, MainMenuSwf.Identify(good[..(good.Length / 2)]));
		Assert.Equal(MainMenuBuild.Unknown, MainMenuSwf.Identify(Build(false, "MainListPanel_45")[..20]));
		Assert.Equal(MainMenuBuild.Unknown, MainMenuSwf.Identify("not a swf file"u8.ToArray()));
	}

	[RequiresFallout4]
	public void IdentifiesTheInstalledGamesMainMenu()
	{
		var install = InstallFinder.FindPath(GameProfileTests.LoadFallout4())!;
		var archive = Path.Combine(install, "Data", "Fallout4 - Interface.ba2");
		var entry = Ba2Reader.Read(archive).Single(static e =>
			e.Path.Replace('/', '\\').Equals(@"Interface\MainMenu.swf", StringComparison.OrdinalIgnoreCase));

		var data = Ba2Reader.ReadStart(archive, entry, (int)entry.UnpackedSize);

		Assert.NotEqual(MainMenuBuild.Unknown, MainMenuSwf.Identify(data));
	}
}
