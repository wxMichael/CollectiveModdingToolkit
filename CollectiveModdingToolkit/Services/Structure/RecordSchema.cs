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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Mutagen.Bethesda.Plugins;

namespace CollectiveModdingToolkit.Services.Structure;

/// <summary>The subrecords of one record type.</summary>
internal sealed class RecordSchema(SchemaNode[] members, bool unordered, IEnumerable<RecordType> skipped)
{
	private readonly HashSet<RecordType> _known = [.. members.SelectMany(static m => m.Signatures)];
	private readonly HashSet<RecordType> _skipped = [.. skipped];

	/// <summary>
	///     Describes what xEdit would report about a record's subrecords, or null if nothing. That's subrecords that are
	///     missing members or unexpected/out of order.
	/// </summary>
	/// <param name="signatures">The record's subrecords, in order.</param>
	/// <param name="choices">Which member each decided union takes, by the position of the subrecord that says.</param>
	/// <param name="checkRequired">False for a partial form, which holds little on purpose.</param>
	/// <param name="notRequired">Members this record can do without, despite its type requiring them.</param>
	public string? Check(IReadOnlyList<RecordType> signatures, IReadOnlyDictionary<int, int>? choices = null,
		bool checkRequired = true, IReadOnlySet<RecordType>? notRequired = null)
	{
		var cursor = new SubrecordCursor(signatures, choices);
		var used = new bool[members.Length];
		var index = 0;

		while (!cursor.AtEnd)
		{
			var signature = cursor.Current;
			if (_skipped.Contains(signature))
			{
				cursor.Advance();
				continue;
			}

			if (!_known.Contains(signature))
			{
				cursor.Reject();
				continue;
			}

			if (unordered)
			{
				index = Array.FindIndex(members, m => m.CanStart(signature));
				if (index < 0)
				{
					cursor.Reject();
					continue;
				}
			}
			else
			{
				if (index >= members.Length)
				{
					cursor.Reject();
					continue;
				}

				if (!members[index].CanStart(signature))
				{
					index++;
					continue;
				}
			}

			used[index] = true;
			members[index].Match(cursor);
			if (!unordered) index++;
		}

		List<string> problems = [];
		if (cursor.Unexpected.Count > 0)
			problems.Add($"unexpected (or out of order) subrecord {Join(cursor.Unexpected)}");

		var missing = members.Where((m, i) => m.IsRequired && !used[i]).Select(static m => m.FirstSignature)
			.Where(s => notRequired?.Contains(s) != true).ToList();
		if (checkRequired && missing.Count > 0) problems.Add($"missing required {Join(missing)}");

		return problems.Count == 0 ? null : string.Join("; ", problems);
	}

	private static string Join(IEnumerable<RecordType> signatures) =>
		string.Join(", ", signatures.Select(PluginStructure.Printable));
}

/// <summary>Reads the record definitions written by <c>xDump -Export JSON</c>.</summary>
internal static class RecordSchemas
{
	public static IReadOnlyDictionary<RecordType, RecordSchema> Load(string resource)
	{
		using var stream = typeof(RecordSchemas).Assembly.GetManifestResourceStream(resource) ??
		                   throw new FileNotFoundException($"Embedded resource {resource} is missing.");
		using var json = JsonDocument.Parse(stream);

		return json.RootElement.GetProperty("records").EnumerateObject().ToDictionary(
			static record => new RecordType(record.Name),
			static record => new RecordSchema(
				Members(record.Value),
				Flag(record.Value, "unordered"),
				Types(record.Value, "skip").Concat(Types(record.Value, "ignored"))));
	}

	private static SchemaNode Node(JsonElement node)
	{
		var required = Flag(node, "required");
		var terminator = Flag(node, "terminator");

		return node.GetProperty("type").GetString() switch
		{
			"subrecord" => new SubrecordNode([.. Types(node, "signatures")])
				{ IsRequired = required, IsTerminator = terminator },
			"struct" => new StructNode(Members(node), Flag(node, "unordered"), Flag(node, "anyStart"),
				Types(node, "skip")) { IsRequired = required, IsTerminator = terminator },
			"array" => new ArrayNode(Node(node.GetProperty("element")))
				{ IsRequired = required, IsTerminator = terminator },
			"union" => new UnionNode(Members(node), Flag(node, "decider")) { IsRequired = required, IsTerminator = terminator },
			var type => throw new InvalidDataException($"Unknown record member type: {type}"),
		};
	}

	private static SchemaNode[] Members(JsonElement node) =>
		[.. node.GetProperty("members").EnumerateArray().Select(Node)];

	private static bool Flag(JsonElement node, string name) =>
		node.TryGetProperty(name, out var value) && value.GetBoolean();

	private static IEnumerable<RecordType> Types(JsonElement node, string name) =>
		node.TryGetProperty(name, out var values)
			? values.EnumerateArray().Select(static v => new RecordType(v.GetString()!))
			: [];
}
