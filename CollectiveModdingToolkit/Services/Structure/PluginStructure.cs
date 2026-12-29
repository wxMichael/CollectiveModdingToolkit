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

/*
 * Parts of this file are ported from xEdit (https://github.com/TES5Edit/TES5Edit).
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at https://mozilla.org/MPL/2.0/.
 */

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Binary.Headers;
using Noggog;

namespace CollectiveModdingToolkit.Services.Structure;

/// <summary>A record whose contents aren't what its type allows.</summary>
/// <param name="FormId">The form ID as stored in the file, so relative to its masters.</param>
internal readonly record struct RecordProblem(uint FormId, string Signature, string? EditorId, string Message);

/// <summary>Everything wrong with a plugin's layout.</summary>
internal sealed class StructureReport
{
	/// <summary>The most entries either list keeps. A badly broken file could otherwise produce millions.</summary>
	public const int Limit = 200;

	public List<string> Masters { get; } = [];

	/// <summary>Damaged or misplaced groups and records.</summary>
	public List<string> Errors { get; } = [];

	/// <summary>Records with unexpected, misordered or missing subrecords.</summary>
	public List<RecordProblem> Records { get; } = [];

	/// <summary>"Light" or "Medium" if the plugin is one, which limits how high it can number its records.</summary>
	public string? Size { get; set; }

	/// <summary>The highest number a plugin of this <see cref="Size" /> can give a record of its own.</summary>
	public uint MaxObjectId { get; set; } = 0xFFFFFF;

	/// <summary>The plugin's own records numbered above <see cref="MaxObjectId" />.</summary>
	public List<RecordProblem> OutOfRange { get; } = [];

	/// <summary>Records whose master index is past the plugin's own. xEdit calls these HITMEs.</summary>
	public List<RecordProblem> BadMasterIndex { get; } = [];

	public int ErrorCount { get; private set; }
	public int RecordCount { get; private set; }
	public int OutOfRangeCount { get; private set; }
	public int BadMasterIndexCount { get; private set; }

	public void Add(string error)
	{
		if (ErrorCount++ < Limit) Errors.Add(error);
	}

	public void Add(RecordProblem problem)
	{
		if (RecordCount++ < Limit) Records.Add(problem);
	}

	public void AddOutOfRange(RecordProblem problem)
	{
		if (OutOfRangeCount++ < Limit) OutOfRange.Add(problem);
	}

	public void AddBadMasterIndex(RecordProblem problem)
	{
		if (BadMasterIndexCount++ < Limit) BadMasterIndex.Add(problem);
	}
}

/// <summary>
///     Walks every group, record and subrecord of a plugin as they are laid out on disk, which the parsed mod no longer
///     shows.
/// </summary>
internal sealed class PluginStructure
{
	private const int HeaderLength = 24;
	private const uint CompressedFlag = 0x40000;

	// Group types
	private const int Top = 0;
	private const int WorldChildren = 1;
	private const int InteriorBlock = 2;
	private const int InteriorSubBlock = 3;
	private const int ExteriorBlock = 4;
	private const int ExteriorSubBlock = 5;
	private const int CellChildren = 6;
	private const int TopicChildren = 7;
	private const int CellPersistent = 8;
	private const int CellTemporary = 9;
	private const int QuestChildren = 10;
	private readonly HashSet<(int Type, uint Label)> _childGroups = [];
	private readonly bool _lightExtension;
	private readonly HashSet<uint> _parents = [];

	private readonly StructureReport _report = new();
	private readonly StructureRules _rules;
	private readonly CancellationToken _token;

	private PluginStructure(StructureRules rules, bool lightExtension, CancellationToken token)
	{
		_rules = rules;
		_lightExtension = lightExtension;
		_token = token;
	}

	public static StructureReport Check(string path, StructureRules rules,
		CancellationToken token = default)
	{
		using var stream = File.OpenRead(path);
		var lightExtension = Path.GetExtension(path).Equals(".esl", StringComparison.OrdinalIgnoreCase);
		return Check(stream, rules, token, lightExtension);
	}

	/// <param name="lightExtension">The file is an .esl, which makes it light whatever its flags say.</param>
	public static StructureReport Check(Stream stream, StructureRules rules,
		CancellationToken token = default, bool lightExtension = false)
	{
		var check = new PluginStructure(rules, lightExtension, token);
		check.Read(stream);
		return check._report;
	}

	/// <summary>A signature safe to show, as invalid files hold any bytes there.</summary>
	public static string Printable(RecordType signature) =>
		string.Concat(signature.Type.Select(static c => c is > ' ' and <= '~' ? c : '?'));

	/// <summary>Reads one top-level group at a time, so the whole file is never in memory.</summary>
	private void Read(Stream stream)
	{
		var header = new byte[HeaderLength];
		HashSet<string> seenGroups = [];

		for (var first = true; stream.Position < stream.Length; first = false)
		{
			_token.ThrowIfCancellationRequested();

			var offset = stream.Position;
			var remaining = stream.Length - offset;
			if (remaining < HeaderLength)
			{
				_report.Add($"{remaining} stray bytes at the end of the file");
				return;
			}

			stream.ReadExactly(header);
			var isGroup = header.AsSpan(0, 4).SequenceEqual("GRUP"u8);
			long length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
			if (!isGroup) length += HeaderLength;

			if (length < HeaderLength || length > remaining || length > Array.MaxLength)
			{
				_report.Add($"The {(isGroup ? "group" : "record")} at offset 0x{offset:X} has an impossible size");
				return;
			}

			var data = new byte[length];
			header.CopyTo(data, 0);
			stream.ReadExactly(data.AsSpan(HeaderLength));
			ReadOnlyMemorySlice<byte> slice = data;

			if (first)
			{
				if (isGroup || !header.AsSpan(0, 4).SequenceEqual("TES4"u8))
				{
					_report.Add("The file doesn't start with a TES4 header");
					return;
				}

				ReadMasters(slice);
				ReadSize(_rules.Meta.MajorRecord(slice).MajorRecordFlags);
				CheckRecord(_rules.Meta.MajorRecord(slice), Top);
				continue;
			}

			if (!isGroup)
			{
				_report.Add($"The record at offset 0x{offset:X} is outside of any group");
				continue;
			}

			var group = _rules.Meta.Group(slice);
			if (group.GroupType != Top)
			{
				_report.Add($"The group at offset 0x{offset:X} can't be at the top level (type {group.GroupType})");
				continue;
			}

			var label = group.ContainedRecordType;
			if (!_rules.TopGroups.Contains(label.Type))
			{
				_report.Add($"Unknown top-level group {Printable(label)}");
				continue;
			}

			if (!seenGroups.Add(label.Type)) _report.Add($"Duplicated top-level group {label.Type}");
			if (group.Content.Length == 0) _report.Add($"Empty top-level group {label.Type}");

			ReadGroup(group.Content, Top, label.Type);
		}
	}

	private void ReadMasters(ReadOnlyMemorySlice<byte> data)
	{
		try
		{
			foreach (var subrecord in _rules.Meta.MajorRecord(data).EnumerateSubrecords())
				if (subrecord.RecordType.Type == "MAST")
					_report.Masters.Add(Encoding.Latin1.GetString(subrecord.Content.Span).TrimEnd('\0'));
		}
		catch (ArgumentException)
		{
			_report.Add("The TES4 header is damaged");
		}
	}

	private void ReadSize(int flags)
	{
		if (_rules.LightFlag != 0 && (_lightExtension || (flags & _rules.LightFlag) != 0))
			(_report.Size, _report.MaxObjectId) = ("Light", 0xFFF);
		else if ((flags & _rules.MediumFlag) != 0)
			(_report.Size, _report.MaxObjectId) = ("Medium", 0xFFFF);
	}

	/// <summary>Checks what a record's form ID says about it.</summary>
	private void CheckFormId(uint formId, string signature, string? editorId)
	{
		var index = formId >> 24;
		var objectId = formId & 0xFFFFFF;

		// An index past the masters still means the plugin's own record.
		if (index >= _report.Masters.Count && objectId > _report.MaxObjectId)
			_report.AddOutOfRange(new RecordProblem(formId, signature, editorId,
				$"numbered above {_report.MaxObjectId:X}"));
		else if (index > _report.Masters.Count)
			_report.AddBadMasterIndex(new RecordProblem(formId, signature, editorId,
				$"master index {index:X2}, should be {_report.Masters.Count:X2}"));
	}

	/// <param name="topLabel">The record type of the top-level group this is inside.</param>
	private void ReadGroup(ReadOnlyMemorySlice<byte> content, int type, string topLabel)
	{
		HashSet<(int Type, uint Label)> siblings = [];

		while (content.Length > 0)
		{
			_token.ThrowIfCancellationRequested();

			// Without a size that fits there's no finding the next item, so the rest of this group is skipped.
			if (content.Length < HeaderLength)
			{
				_report.Add($"{content.Length} stray bytes at the end of a group in {topLabel}");
				return;
			}

			var isGroup = content.Span[..4].SequenceEqual("GRUP"u8);
			long length = BinaryPrimitives.ReadUInt32LittleEndian(content.Span[4..]);
			if (!isGroup) length += HeaderLength;

			if (length < HeaderLength || length > content.Length)
			{
				_report.Add($"A {(isGroup ? "group" : "record")} in {topLabel} has an impossible size");
				return;
			}

			if (isGroup)
			{
				var group = _rules.Meta.Group(content);
				var label = BinaryPrimitives.ReadUInt32LittleEndian(content.Span[8..]);

				if (!CanContain(type, topLabel, group.GroupType))
				{
					_report.Add($"A group of type {group.GroupType} is misplaced in {topLabel}");
				}
				else
				{
					CheckParent(group.GroupType, label);
					if (!siblings.Add((group.GroupType, label))) CheckRepeat(group.GroupType, label);
					ReadGroup(group.Content, group.GroupType, topLabel);
				}
			}
			else
			{
				var record = _rules.Meta.MajorRecord(content);
				var signature = record.RecordType.Type;
				var formId = record.FormID.Raw;

				if (!CanContain(type, topLabel, signature))
					_report.Add($"A {Printable(record.RecordType)} record ({formId:X8}) is misplaced in {topLabel}");
				else
					CheckRecord(record, type);

				if (signature is "WRLD" or "CELL" or "DIAL") _parents.Add(formId);
			}

			content = content.Slice((int)length);
		}
	}

	private bool CanContain(int type, string topLabel, string record) => type switch
	{
		Top => record == topLabel,
		WorldChildren or InteriorSubBlock or ExteriorSubBlock => record == "CELL",
		TopicChildren => record == "INFO",
		CellPersistent or CellTemporary => _rules.Placed.Contains(record),
		QuestChildren => _rules.QuestChildren.Contains(record),
		_ => false,
	};

	private static bool CanContain(int type, string topLabel, int child) => type switch
	{
		Top => (topLabel, child) is ("CELL", InteriorBlock) or ("WRLD", WorldChildren) or ("QUST", QuestChildren),
		WorldChildren => child is ExteriorBlock or CellChildren,
		InteriorBlock => child == InteriorSubBlock,
		ExteriorBlock => child == ExteriorSubBlock,
		InteriorSubBlock or ExteriorSubBlock => child == CellChildren,
		CellChildren => child is CellPersistent or CellTemporary,
		QuestChildren => child == TopicChildren,
		_ => false,
	};

	/// <summary>
	///     Reports what xEdit does about the groups holding children of a world, cell, or topic. Quest children may
	///     stand alone, when a plugin adds dialogue to a master's quest without overriding it.
	/// </summary>
	private void CheckParent(int type, uint formId)
	{
		var parent = type switch
		{
			WorldChildren => "WRLD",
			CellChildren => "CELL",
			TopicChildren => "DIAL",
			_ => null,
		};
		if (parent == null) return;

		if (!_parents.Contains(formId))
			_report.Add($"The file has children of {parent} {formId:X8}, but no record overriding it");

		if (!_childGroups.Add((type, formId)))
			_report.Add($"{parent} {formId:X8} has more than one child group");
	}

	/// <summary>
	///     Reports a block, or a cell's persistent or temporary group, appearing twice in the same group. xEdit merges
	///     them as it loads. It leaves interior blocks as they are, and <see cref="CheckParent" /> covers the groups
	///     belonging to a record.
	/// </summary>
	private void CheckRepeat(int type, uint label)
	{
		var message = type switch
		{
			ExteriorBlock => "A worldspace has the same exterior block twice",
			ExteriorSubBlock => "A worldspace has the same exterior sub-block twice",
			CellPersistent => $"CELL {label:X8} has more than one persistent group",
			CellTemporary => $"CELL {label:X8} has more than one temporary group",
			_ => null,
		};
		if (message != null) _report.Add(message);
	}

	/// <param name="groupType">The type of the group directly holding the record.</param>
	private void CheckRecord(MajorRecordFrame record, int groupType)
	{
		List<RecordType> signatures = [];
		Dictionary<int, int>? choices = null;
		HashSet<int>? empty = null;
		string? editorId = null;

		var badChecksum = false;

		try
		{
			var readable = record;
			if (record.IsCompressed)
				try
				{
					readable = record.Decompress(out _);
				}
				catch (Exception e) when (e is not OperationCanceledException)
				{
					readable = DecompressIgnoringChecksum(record);
					badChecksum = true;
				}

			foreach (var subrecord in readable.EnumerateSubrecords())
			{
				if (signatures.Count == 0 && subrecord.RecordType.Type == "EDID")
					editorId = Encoding.Latin1.GetString(subrecord.Content.Span).TrimEnd('\0');

				if (_rules.UnionChoice(record.RecordType, subrecord) is { } choice)
					(choices ??= [])[signatures.Count] = choice;

				if (subrecord.ContentLength == 0) (empty ??= []).Add(signatures.Count);

				signatures.Add(subrecord.RecordType);
			}
		}
		catch (Exception e) when (e is not OperationCanceledException)
		{
			_report.Add(new RecordProblem(record.FormID.Raw, record.RecordType.Type, editorId,
				record.IsCompressed ? "damaged compressed data" : "damaged subrecord data"));
			return;
		}

		var type = record.RecordType.Type;
		string? message = null;

		CheckFormId(record.FormID.Raw, type, editorId);

		if (record.IsDeleted)
		{
			// A deleted reference keeps the record it places.
			var contents = signatures.Where(s => s.Type != "NAME" || !_rules.References.Contains(type)).Distinct()
				.ToList();
			if (contents.Count > 0)
				message = $"marked as deleted, but contains {string.Join(", ", contents.Select(Printable))}";
		}
		else if (_rules.Records.TryGetValue(record.RecordType, out var schema))
		{
			var partial = (record.MajorRecordFlags & _rules.PartialFormFlag) != 0 && _rules.PartialForms.Contains(type);
			message = schema.Check(signatures, choices, empty, partial,
				_rules.NotRequired(record.RecordType, groupType));
		}

		// xEdit warns about this and reads the record anyway.
		if (badChecksum)
			message = string.Join("; ", new[] { "compressed data doesn't match its checksum", message }
				.Where(static m => m != null));

		if (message != null) _report.Add(new RecordProblem(record.FormID.Raw, type, editorId, message));
	}

	/// <summary>
	///     Reads compressed data whose only fault is its checksum: a valid zlib header, followed by data inflating to
	///     exactly the stated size.
	/// </summary>
	private MajorRecordFrame DecompressIgnoringChecksum(MajorRecordFrame record)
	{
		const int sizeLength = 4, zlibHeaderLength = 2, checksumLength = 4;

		var content = record.Content.Span;
		if (content.Length < sizeLength + zlibHeaderLength + checksumLength ||
		    (content[sizeLength] & 0x0F) != 8 ||
		    BinaryPrimitives.ReadUInt16BigEndian(content[sizeLength..]) % 31 != 0 ||
		    (content[sizeLength + 1] & 0x20) != 0)
			throw new InvalidDataException("Not zlib data");

		var length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(content));
		var data = new byte[checked(HeaderLength + length)];
		record.HeaderData.Span[..HeaderLength].CopyTo(data);
		BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), length);
		var flags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8));
		BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), flags & ~CompressedFlag);

		using var deflate = new DeflateStream(
			new MemoryStream(content[(sizeLength + zlibHeaderLength)..^checksumLength].ToArray()),
			CompressionMode.Decompress);
		deflate.ReadExactly(data.AsSpan(HeaderLength));
		if (deflate.ReadByte() != -1) throw new InvalidDataException("Longer than its stated size");

		return _rules.Meta.MajorRecord(data);
	}
}
