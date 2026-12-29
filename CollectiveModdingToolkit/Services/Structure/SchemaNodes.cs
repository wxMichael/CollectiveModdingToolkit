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
using System.Linq;
using Mutagen.Bethesda.Plugins;

namespace CollectiveModdingToolkit.Services.Structure;

/// <summary>A position in a record's subrecords while they are matched against its schema.</summary>
/// <param name="choices">The values of a scene's ANAM subrecords, by position.</param>
/// <param name="empty">The positions of the subrecords holding no data.</param>
internal sealed class SubrecordCursor(
	IReadOnlyList<RecordType> signatures,
	IReadOnlyDictionary<int, int>? choices = null,
	IReadOnlySet<int>? empty = null)
{
	public int Position { get; private set; }
	public bool AtEnd => Position >= signatures.Count;
	public RecordType Current => signatures[Position];

	/// <summary>The type of the last scene action passed, which decides what the rest of it holds.</summary>
	public int? Choice { get; private set; }

	/// <summary>Subrecords that fit nowhere.</summary>
	public List<RecordType> Unexpected { get; } = [];

	/// <summary>Subrecords that found their place, in order.</summary>
	public List<RecordType> Accepted { get; } = [];

	/// <summary>Subrecords holding nothing where data is required, with how many bytes are expected.</summary>
	public List<(RecordType Signature, int Size)> Empty { get; } = [];

	/// <summary>Passes over a subrecord in its place.</summary>
	/// <param name="size">The fewest bytes it may hold, or 0 if it may be empty.</param>
	public void Accept(int size)
	{
		if (size > 0 && empty?.Contains(Position) == true) Empty.Add((Current, size));
		Accepted.Add(Current);
		Advance();
	}

	/// <summary>Passes over a subrecord that fits nowhere, as xEdit does.</summary>
	public void Reject()
	{
		if (!Unexpected.Contains(Current)) Unexpected.Add(Current);
		Advance();
	}

	public void Advance()
	{
		if (choices != null && choices.TryGetValue(Position, out var type)) Choice = type;
		Position++;
	}
}

/// <summary>
///     Which subrecords a record may hold, and in what order. The nodes and the way they match follow xEdit's
///     definitions, which they are exported from.
/// </summary>
internal abstract class SchemaNode
{
	/// <summary>A record must have this. xEdit only checks it for a record's own members.</summary>
	public bool IsRequired { get; init; }

	/// <summary>Nothing else in the enclosing struct follows this.</summary>
	public bool IsTerminator { get; init; }

	/// <summary>A partial form may still hold this. xEdit only checks it for a record's own members.</summary>
	public bool IsKeptInPartialForm { get; init; }

	/// <summary>Every signature used by this node or below it.</summary>
	public HashSet<RecordType> Signatures { get; } = [];

	/// <summary>The signature to name when this node is missing.</summary>
	public abstract RecordType FirstSignature { get; }

	public abstract bool CanStart(RecordType signature);

	/// <summary>Consumes this node's subrecords. Only called when <see cref="CanStart" /> is true.</summary>
	public abstract void Match(SubrecordCursor cursor);
}

/// <summary>One subrecord, which may go by more than one signature.</summary>
internal sealed class SubrecordNode : SchemaNode
{
	public SubrecordNode(RecordType[] signatures)
	{
		FirstSignature = signatures[0];
		Signatures.UnionWith(signatures);
	}

	/// <summary>The fewest bytes of data it may hold, or 0 if it may be empty.</summary>
	public int Size { get; init; }

	public override RecordType FirstSignature { get; }
	public override bool CanStart(RecordType signature) => Signatures.Contains(signature);
	public override void Match(SubrecordCursor cursor) => cursor.Accept(Size);
}

/// <summary>Members that belong together, each appearing at most once.</summary>
internal sealed class StructNode : SchemaNode
{
	private readonly bool _anyStart;
	private readonly SchemaNode[] _members;
	private readonly HashSet<RecordType> _skipped;
	private readonly bool _unordered;

	public StructNode(SchemaNode[] members, bool unordered, bool anyStart, IEnumerable<RecordType> skipped)
	{
		_members = members;
		_unordered = unordered;
		_anyStart = anyStart;
		_skipped = [.. skipped];
		foreach (var member in members) Signatures.UnionWith(member.Signatures);
	}

	public override RecordType FirstSignature => _members[0].FirstSignature;

	public override bool CanStart(RecordType signature) =>
		_unordered || _anyStart ? Signatures.Contains(signature) : _members[0].CanStart(signature);

	public override void Match(SubrecordCursor cursor)
	{
		var used = new bool[_members.Length];
		var index = 0;

		while (!cursor.AtEnd && index < _members.Length)
		{
			var signature = cursor.Current;
			if (!Signatures.Contains(signature))
			{
				if (!_skipped.Contains(signature)) break;

				cursor.Advance();
				continue;
			}

			if (_unordered)
			{
				index = Array.FindIndex(_members, m => m.CanStart(signature));
				if (index < 0)
				{
					cursor.Reject();
					index = 0;
					continue;
				}
			}

			var member = _members[index];
			if (!member.CanStart(signature))
			{
				index++;
				continue;
			}

			if (used[index]) break;

			used[index] = true;
			member.Match(cursor);
			if (member.IsTerminator) break;

			index = _unordered ? 0 : index + 1;
		}
	}
}

/// <summary>A member that may repeat.</summary>
internal sealed class ArrayNode : SchemaNode
{
	private readonly SchemaNode _item;

	public ArrayNode(SchemaNode item)
	{
		_item = item;
		Signatures.UnionWith(item.Signatures);
	}

	public override RecordType FirstSignature => _item.FirstSignature;
	public override bool CanStart(RecordType signature) => _item.CanStart(signature);

	public override void Match(SubrecordCursor cursor)
	{
		while (!cursor.AtEnd && _item.CanStart(cursor.Current)) _item.Match(cursor);
	}
}

/// <summary>One of several members.</summary>
internal sealed class UnionNode : SchemaNode
{
	private readonly bool _decided;
	private readonly SchemaNode[] _members;

	/// <param name="members">The alternatives, in the order xEdit numbers them.</param>
	/// <param name="decided">
	///     The scene action type picks the alternative. It's the only kind of decider Fallout 4's definitions use.
	/// </param>
	public UnionNode(SchemaNode[] members, bool decided)
	{
		_members = members;
		_decided = decided;
		foreach (var member in members) Signatures.UnionWith(member.Signatures);
	}

	public override RecordType FirstSignature => _members[0].FirstSignature;
	public override bool CanStart(RecordType signature) => _members.Any(m => m.CanStart(signature));

	public override void Match(SubrecordCursor cursor)
	{
		var signature = cursor.Current;
		// A subrecord the decided member can't take goes to whichever member can, as in xEdit.
		var member = _decided && cursor.Choice is { } type &&
		             type < _members.Length && _members[type].CanStart(signature)
			? _members[type]
			: _members.First(m => m.CanStart(signature));

		member.Match(cursor);
	}
}
