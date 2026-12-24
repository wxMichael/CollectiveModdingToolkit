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

using System.Collections.Generic;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Binary.Headers;
using Mutagen.Bethesda.Plugins.Meta;

namespace CollectiveModdingToolkit.Services.Structure;

/// <summary>Everything <see cref="PluginStructure" /> needs to know about one game's plugins.</summary>
internal abstract class StructureRules
{
	/// <summary>The sizes of the game's group, record and subrecord headers.</summary>
	public abstract GameConstants Meta { get; }

	/// <summary>The subrecords each record type may hold.</summary>
	public abstract IReadOnlyDictionary<RecordType, RecordSchema> Records { get; }

	/// <summary>Record types that have a top-level group. xEdit accepts them in any order.</summary>
	public abstract IReadOnlySet<string> TopGroups { get; }

	/// <summary>Record types found in a cell's persistent and temporary groups.</summary>
	public abstract IReadOnlySet<string> Placed { get; }

	/// <summary>Placed records that are a copy of a base record, which they keep when deleted.</summary>
	public abstract IReadOnlySet<string> References { get; }

	/// <summary>Record types found in a quest's child group. Empty for games whose quests have none.</summary>
	public abstract IReadOnlySet<string> QuestChildren { get; }

	/// <summary>The record types xEdit lets be partial forms.</summary>
	public abstract IReadOnlySet<string> PartialForms { get; }

	/// <summary>The record header flag marking a partial form.</summary>
	public abstract int PartialFormFlag { get; }

	/// <summary>The header flag marking a light plugin, or 0 if the game has none.</summary>
	public abstract int LightFlag { get; }

	/// <summary>The header flag marking a medium plugin, or 0 if the game has none.</summary>
	public abstract int MediumFlag { get; }

	/// <summary>Required members xEdit doesn't ask for because of where the record is.</summary>
	/// <param name="groupType">The type of the group directly holding the record.</param>
	public virtual IReadOnlySet<RecordType>? NotRequired(RecordType record, int groupType) => null;

	/// <summary>
	///     The member a decided union takes, if this subrecord is the one that says. It applies to the unions from here
	///     until the next subrecord with the same signature.
	/// </summary>
	public virtual int? UnionChoice(RecordType record, SubrecordFrame subrecord) => null;
}
