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
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services.Structure;
using CollectiveModdingToolkit.Services.Structure.Fallout4;
using Mutagen.Bethesda.Plugins;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public class PluginStructureTests
{
	private static byte[] Subrecord(string signature)
	{
		var data = new byte[10];
		Encoding.ASCII.GetBytes(signature, data);
		data[4] = 4;
		return data;
	}

	private static byte[] Record(string signature, params byte[][] subrecords)
	{
		var body = subrecords.SelectMany(static s => s).ToArray();
		var header = new byte[24];
		Encoding.ASCII.GetBytes(signature, header);
		BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), body.Length);
		BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), 0x800);
		return [.. header, .. body];
	}

	private static byte[] Group(string label, params byte[][] records)
	{
		var body = records.SelectMany(static r => r).ToArray();
		var header = new byte[24];
		"GRUP"u8.CopyTo(header);
		BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), body.Length + header.Length);
		Encoding.ASCII.GetBytes(label, header.AsSpan(8));
		return [.. header, .. body];
	}

	private static byte[] Header(string subrecords) =>
		Record("TES4", [.. subrecords.Split(' ').Select(Subrecord)]);

	private static StructureReport Check(params byte[][] groups)
	{
		using var stream = new MemoryStream([.. Header("HEDR CNAM INTV INCC"), .. groups.SelectMany(static g => g)]);
		return PluginStructure.Check(stream, Fallout4StructureRules.Instance);
	}

	private static StructureReport CheckRecord(string type, params string[] subrecords) =>
		Check(Group(type, Record(type, [.. subrecords.Select(Subrecord)])));

	[Theory]
	[InlineData("KYWD", "EDID CNAM TNAM FULL")]
	[InlineData("STAT", "EDID OBND MODL MODT DNAM MNAM NVNM")]
	[InlineData("STAT", "EDID DNAM MODT OBND")]
	// Unordered records, where xEdit doesn't mind a member being split or repeated
	[InlineData("STAT", "EDID OBND DNAM EDID")]
	[InlineData("CELL", "EDID DATA LTMP XOWN XILL XRNK")]
	[InlineData("PERK", "EDID FULL DESC CTDA CIS2 CTDA DATA PRKE DATA PRKC CTDA EPFT EPFD PRKF PRKE DATA PRKF")]
	public void ValidRecordsPass(string type, string subrecords)
	{
		var report = CheckRecord(type, subrecords.Split(' '));

		Assert.Empty(report.Errors);
		Assert.Empty(report.Records);
	}

	[Theory]
	[InlineData("KYWD", "EDID CNAM CNAM TNAM",
		"unexpected (or out of order) subrecord CNAM, TNAM; missing required TNAM")]
	[InlineData("KYWD", "EDID KWDA CNAM TNAM VMAD", "unexpected (or out of order) subrecord KWDA, VMAD")]
	[InlineData("KYWD", "EDID TNAM CNAM", "unexpected (or out of order) subrecord CNAM; missing required CNAM")]
	[InlineData("KYWD", "EDID", "missing required CNAM, TNAM")]
	public void WrongSubrecordsAreReported(string type, string subrecords, string message)
	{
		var problem = Assert.Single(CheckRecord(type, subrecords.Split(' ')).Records);

		Assert.Equal(message, problem.Message);
		Assert.Equal(0x800u, problem.FormId);
	}

	/// <summary>A scene action's type decides which subrecords it holds, and in what order.</summary>
	[Theory]
	[InlineData(0, "DATA DMAX DMIN HTID", 0)]
	[InlineData(0, "DATA HTID DMAX", 1)]
	[InlineData(6, "DATA HTID DMAX", 0)]
	// xEdit takes a subrecord belonging to another type of action
	[InlineData(1, "DATA DMAX", 0)]
	public void SceneActionsFollowTheirType(int type, string subrecords, int problems)
	{
		var action = Subrecord("ANAM")[..8];
		action[4] = 2;
		action[6] = (byte)type;
		var end = Subrecord("ANAM")[..6];
		end[4] = 0;

		var report = Check(Group("QUST", Record("QUST")), Group("SCEN",
			Record("SCEN", [action, .. subrecords.Split(' ').Select(Subrecord), end])));

		Assert.Equal(problems,
			report.Records.Count(static r => r.Message.StartsWith("unexpected", StringComparison.Ordinal)));
	}

	private static byte[] Group(int type, params byte[][] contents)
	{
		var group = Group("\0\0\0\0", contents);
		BinaryPrimitives.WriteInt32LittleEndian(group.AsSpan(12), type);
		return group;
	}

	[Fact]
	public void TheHeaderIsChecked()
	{
		using var stream = new MemoryStream(Header("HEDR INTV"));

		var problem = Assert.Single(PluginStructure.Check(stream, Fallout4StructureRules.Instance).Records);

		Assert.Equal("missing required CNAM", problem.Message);
	}

	[Fact]
	public void OnlyInteriorCellsNeedALightingTemplate()
	{
		var cell = Record("CELL", Subrecord("EDID"), Subrecord("DATA"));

		var interior = Check(Group("CELL", Group(2, Group(3, cell))));
		Assert.Equal("missing required LTMP", Assert.Single(interior.Records).Message);

		var world = Check(Group("WRLD", Group(1, cell, Group(4, Group(5, cell)))));
		Assert.DoesNotContain(world.Records, static r => r.Signature == "CELL");
	}

	[Fact]
	public void MisplacedRecordsAndGroupsAreReported()
	{
		Assert.Single(Check(Group("KYWD", Record("STAT"))).Errors);
		Assert.Single(Check(Group("ZZZZ", Record("ZZZZ"))).Errors, static e => e.StartsWith("Unknown"));
		Assert.Single(Check(Record("KYWD")).Errors);
		Assert.Single(Check(Group("KYWD")).Errors);
		Assert.Single(Check(Group("KYWD", Record("KYWD", [.. "EDID CNAM TNAM".Split(' ').Select(Subrecord)])),
			Group("KYWD", Record("KYWD", [.. "EDID CNAM TNAM".Split(' ').Select(Subrecord)]))).Errors);
	}

	[Theory]
	[InlineData(4, 1)]
	[InlineData(5, 1)]
	[InlineData(8, 1)]
	[InlineData(9, 1)]
	[InlineData(2, 0)] // xEdit leaves repeated interior blocks alone
	public void RepeatedGroupsAreReported(int type, int errors)
	{
		var parent = type switch
		{
			4 => 1,
			5 => 4,
			2 => 0,
			_ => 6,
		};

		var report = parent switch
		{
			0 => Check(Group("CELL", Group(type), Group(type))),
			1 => Check(Group("WRLD", Group(1, Group(type), Group(type)))),
			4 => Check(Group("WRLD", Group(1, Group(4, Group(type), Group(type))))),
			_ => Check(Group("CELL", Group(2, Group(3, Group(6, Group(type), Group(type)))))),
		};

		// The made-up parent groups have no record of their own, which is reported separately.
		Assert.Equal(errors, report.Errors.Count(static e => !e.Contains("no record overriding")));
	}

	/// <summary>Checks a plugin with one master, holding one keyword.</summary>
	private static StructureReport CheckFormId(uint formId, int flags, bool lightExtension = false)
	{
		var header = Header("HEDR CNAM MAST INTV INCC");
		BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), flags);
		var record = Record("KYWD", [.. "EDID CNAM TNAM".Split(' ').Select(Subrecord)]);
		BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(12), formId);

		using var stream = new MemoryStream([.. header, .. Group("KYWD", record)]);
		return PluginStructure.Check(stream, Fallout4StructureRules.Instance, default, lightExtension);
	}

	[Theory]
	[InlineData(0x01000FFFu, 0x200, false, 0)]
	[InlineData(0x01001000u, 0x200, false, 1)]
	[InlineData(0x01001000u, 0, true, 1)]
	[InlineData(0x0100FFFFu, 0x400, false, 0)]
	[InlineData(0x01010000u, 0x400, false, 1)]
	[InlineData(0x01010000u, 0, false, 0)]
	// An override is numbered by its master
	[InlineData(0x00010000u, 0x200, false, 0)]
	public void SmallPluginsHaveAHighestNumber(uint formId, int flags, bool lightExtension, int expected)
	{
		var report = CheckFormId(formId, flags, lightExtension);

		Assert.Equal(expected, report.OutOfRangeCount);
		Assert.Equal(0, report.BadMasterIndexCount);
	}

	[Theory]
	[InlineData(0x00000800u, 0)]
	[InlineData(0x01000800u, 0)]
	[InlineData(0x02000800u, 1)]
	public void MasterIndexesPastTheMasterListAreReported(uint formId, int expected) =>
		Assert.Equal(expected, CheckFormId(formId, 0).BadMasterIndexCount);

	private static RecordSchema Schema() => new(
	[
		new SubrecordNode([new RecordType("EDID")]) { IsKeptInPartialForm = true },
		new SubrecordNode([new RecordType("DATA")]) { Size = 4, IsRequired = true },
		new SubrecordNode([new RecordType("FULL")]),
	], false, []);

	[Fact]
	public void EmptySubrecordsAreReportedWhereDataIsRequired()
	{
		Assert.Equal("empty DATA, expected 4 bytes of data",
			Schema().Check([new RecordType("EDID"), new RecordType("DATA"), new RecordType("FULL")],
				empty: new HashSet<int> { 0, 1, 2 }));
		Assert.Null(Schema().Check([new RecordType("EDID"), new RecordType("DATA")], empty: new HashSet<int> { 0 }));
	}

	[Fact]
	public void PartialFormsMayOnlyKeepSomeMembers()
	{
		Assert.Null(Schema().Check([new RecordType("EDID")], partialForm: true));
		Assert.Equal("a partial form, but contains DATA, FULL",
			Schema().Check([new RecordType("EDID"), new RecordType("DATA"), new RecordType("FULL")],
				partialForm: true));
	}

	/// <summary>xEdit reports missing integers and form IDs in an empty subrecord, but not missing floats.</summary>
	[Theory]
	[InlineData("LVLI", "LVLO", 8)]
	[InlineData("REFR", "XLOC", 9)]
	[InlineData("LGTM", "DALC", 24)]
	[InlineData("REFR", "XBSD", 0)]
	[InlineData("RACE", "PHWT", 0)]
	public void EmptySubrecordsAreReportedAsXEditDoes(string type, string signature, int size)
	{
		var subrecords = new[] { new RecordType(signature) };

		var message = Fallout4StructureRules.Instance.Records[new RecordType(type)]
			.Check(subrecords, empty: new HashSet<int> { 0 });

		if (size == 0)
			Assert.DoesNotContain($"empty {signature}", message ?? "");
		else
			Assert.Contains($"empty {signature}, expected {size} bytes of data", message);
	}

	private static byte[] Compressed(params byte[][] subrecords)
	{
		var body = subrecords.SelectMany(static s => s).ToArray();
		using var packed = new MemoryStream();
		using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, true))
		{
			zlib.Write(body);
		}

		var size = new byte[4];
		BinaryPrimitives.WriteInt32LittleEndian(size, body.Length);
		byte[] content = [.. size, .. packed.ToArray()];

		var header = Record("KYWD")[..];
		BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), content.Length);
		BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), 0x40000);
		return [.. header, .. content];
	}

	[Fact]
	public void RecordsFailingOnlyTheirChecksumAreStillRead()
	{
		var record = Compressed(Subrecord("EDID"), Subrecord("CNAM"));
		record[^1] ^= 0xFF;

		Assert.Equal("compressed data doesn't match its checksum; missing required TNAM",
			Assert.Single(Check(Group("KYWD", record)).Records).Message);

		record[24 + 4] = 0; // No longer a zlib header
		Assert.Equal("damaged compressed data", Assert.Single(Check(Group("KYWD", record)).Records).Message);
	}

	[Fact]
	public void DamagedSizesAreReported()
	{
		var group = Group("KYWD", Record("KYWD", Subrecord("EDID")));

		Assert.Single(Check(group[..^1]).Errors);
		Assert.Single(Check(group, [1, 2, 3]).Errors);

		group[24 + 24 + 4] = 200; // The subrecord now runs past its record.
		Assert.Equal("damaged subrecord data", Assert.Single(Check(group).Records).Message);
	}

	/// <summary>
	///     The official masters don't all have every required member, but xEdit finds nothing out of order in them.
	/// </summary>
	[RequiresFallout4]
	public void OfficialMastersHaveNothingOutOfOrder()
	{
		var data = Path.Combine(InstallFinder.FindPath(GameProfileTests.LoadFallout4())!, "Data");

		foreach (var path in Directory.EnumerateFiles(data).Where(static f =>
			         Path.GetFileName(f) is var name &&
			         (name.StartsWith("Fallout4.", StringComparison.OrdinalIgnoreCase) ||
			          name.StartsWith("DLC", StringComparison.OrdinalIgnoreCase) ||
			          name.StartsWith("cc", StringComparison.OrdinalIgnoreCase)) &&
			         Path.GetExtension(name).ToLowerInvariant() is ".esm" or ".esl"))
		{
			var report = PluginStructure.Check(path, Fallout4StructureRules.Instance);

			Assert.Empty(report.OutOfRange);
			Assert.Empty(report.BadMasterIndex);
			Assert.DoesNotContain(report.Records,
				static r => r.Message.StartsWith("unexpected", StringComparison.Ordinal));
			Assert.All(report.Errors, static e => Assert.Matches("^(Duplicated|Empty) top-level group", e));
		}
	}
}
