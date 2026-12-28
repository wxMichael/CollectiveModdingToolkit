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

using System;
using System.IO;
using System.Linq;
using System.Text;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public class FontsTests
{
	/// <summary>An uncompressed SWF holding only the given tags.</summary>
	private static byte[] Build(params (int Code, byte[] Data)[] tags)
	{
		using MemoryStream body = new();
		body.Write([0, 0, 30, 1, 0]); // Empty stage RECT, frame rate and count.
		foreach (var (code, data) in tags)
		{
			body.Write(BitConverter.GetBytes((ushort)((code << 6) | 0x3F)));
			body.Write(BitConverter.GetBytes(data.Length));
			body.Write(data);
		}

		body.Write([0, 0]); // End tag.

		return [.. "FWS"u8, 15, .. BitConverter.GetBytes((uint)(body.Length + 8)), .. body.ToArray()];
	}

	/// <summary>The start of a DefineFont3 tag, up to its name.</summary>
	private static (int, byte[]) Font(string name)
	{
		var bytes = Encoding.UTF8.GetBytes($"{name}\0");
		return (75, [1, 0, 0, 1, (byte)bytes.Length, .. bytes]);
	}

	[Fact]
	public void ReadsFontNames() =>
		Assert.Equal(["Roboto Condensed", "Brody"],
			Fonts.ReadNames(Build(Font("Roboto Condensed"), Font("Brody"))));

	[Fact]
	public void FilesThatCannotBeFullyReadHaveNoNames()
	{
		Assert.Null(Fonts.ReadNames("not a swf file"u8.ToArray()));
		Assert.Null(Fonts.ReadNames(Build()));
		// Scaleform's compacted font, and fonts imported from another file.
		Assert.Null(Fonts.ReadNames(Build(Font("Brody"), (1005, [0, 0]))));
		Assert.Null(Fonts.ReadNames(Build(Font("Brody"), (71, [0, 0]))));
	}

	[Fact]
	public void ParsesConfigs()
	{
		var config = Fonts.ParseConfig(
			"\uFEFFfontlib \"Interface/fonts_en.swf\"\r\n# map \"$Old\" = \"Gone\" Normal\r\nmap \"$MAIN_Font\" = \"Roboto Condensed\" Normal\r\nvalidNameChars \"abc\"\r\n"u8
				.ToArray());

		Assert.Equal([@"Interface\fonts_en.swf"], config.Libraries);
		Assert.Equal([("$MAIN_Font", "Roboto Condensed")], config.Maps);
	}

	[Fact]
	public void FindsFontsNoFileHas()
	{
		FontConfig config = new([],
			[("$A", "roboto condensed"), ("$B", "Share-TechMono Regular"), ("$C", "Eurostile LT Std")]);

		// Old-Gen's config and font file disagree over "Cyr".
		Assert.Equal([("$B", "Share-TechMono Regular")],
			Fonts.FindMissing(config, ["Roboto Condensed", "Share-TechMono", "Eurostile LT Cyr Std"]));
	}

	[RequiresFallout4]
	public void TheInstalledGamesFontsMatchItsConfig()
	{
		var install = InstallFinder.FindPath(GameProfileTests.LoadFallout4())!;
		var archive = Path.Combine(install, "Data", "Fallout4 - Interface.ba2");
		var entries = Ba2Reader.Read(archive);

		var config = Fonts.ParseConfig(Read(@"Interface\FontConfig.txt"));
		var names = config.Libraries.SelectMany(path => Fonts.ReadNames(Read(path))!);

		Assert.NotEmpty(config.Maps);
		Assert.Empty(Fonts.FindMissing(config, names));

		byte[] Read(string path)
		{
			var entry = entries.Single(e =>
				e.Path.Replace('/', '\\').Equals(path, StringComparison.OrdinalIgnoreCase));
			return Ba2Reader.ReadStart(archive, entry, (int)entry.UnpackedSize);
		}
	}
}
