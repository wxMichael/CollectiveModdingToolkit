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
using CollectiveModdingToolkit.Models;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Binary.Headers;
using Mutagen.Bethesda.Plugins.Meta;

namespace CollectiveModdingToolkit.Services.Structure.Fallout4;

/// <summary>
///     Fallout 4's plugin layout, as xEdit (MPL 2.0) defines it. records.json is exported with
///     <c>xDump -FO4 -Export JSON</c>. The official game masters don't all adhere to it.
/// </summary>
internal sealed class Fallout4StructureRules : StructureRules
{
	private static readonly Lazy<IReadOnlyDictionary<RecordType, RecordSchema>> Schemas =
		new(static () => RecordSchemas.Load("fallout4-records.json"));

	private static readonly IReadOnlySet<RecordType> LightingTemplate = new HashSet<RecordType> { new("LTMP") };

	private Fallout4StructureRules()
	{
	}

	public static Fallout4StructureRules Instance { get; } = new();

	public override GameConstants Meta => GameConstants.Fallout4;

	public override IReadOnlyDictionary<RecordType, RecordSchema> Records => Schemas.Value;

	public override IReadOnlySet<string> TopGroups { get; } = new HashSet<string>(
		("GMST KYWD LCRT AACT TRNS CMPO TXST GLOB DMGT CLAS FACT HDPT EYES RACE SOUN ASPC MGEF LTEX ENCH SPEL ACTI " +
		 "TACT ARMO BOOK CONT DOOR INGR LIGH MISC STAT SCOL MSTT GRAS TREE FLOR FURN WEAP AMMO NPC_ PLYR LVLN KEYM " +
		 "ALCH IDLM NOTE PROJ HAZD BNDS TERM LVLI WTHR CLMT SPGD RFCT REGN NAVI CELL WRLD QUST IDLE PACK CSTY LSCR " +
		 "LVSP ANIO WATR EFSH EXPL DEBR IMGS IMAD FLST PERK BPTD ADDN AVIF CAMS CPTH VTYP MATT IPCT IPDS ARMA ECZN " +
		 "LCTN MESG DOBJ DFOB LGTM MUSC FSTP FSTS SMBN SMQN SMEN DLBR MUST DLVW EQUP RELA SCEN ASTP OTFT ARTO MATO " +
		 "MOVT SNDR DUAL SNCT SOPM COLL CLFM REVB PKIN RFGP AMDL LAYR COBJ OMOD MSWP ZOOM INNR KSSM AECH SCCO AORU " +
		 "SCSN STAG NOCM LENS GDRY OVIS").Split(' '));

	public override IReadOnlySet<string> Placed { get; } = new HashSet<string>
		{ "REFR", "ACHR", "PGRE", "PMIS", "PARW", "PBAR", "PBEA", "PCON", "PFLA", "PHZD", "LAND", "NAVM" };

	public override IReadOnlySet<string> References { get; } = new HashSet<string>
		{ "REFR", "ACHR", "PGRE", "PMIS", "PARW", "PBAR", "PBEA", "PCON", "PFLA", "PHZD" };

	public override IReadOnlySet<string> QuestChildren { get; } = new HashSet<string> { "DLBR", "DIAL", "SCEN" };

	public override IReadOnlySet<string> PartialForms { get; } =
		new HashSet<string> { "CELL", "DIAL", "LCTN", "QUST", "WRLD" };

	public override int PartialFormFlag => 0x4000;

	public override int LightFlag => Magic.Light;

	// Medium plugins need the Medium Masters F4SE plugin.
	public override int MediumFlag => Magic.Medium;

	// xEdit asks for a lighting template on interior cells only, going by where the cell is rather than its flags.
	// Groups of type 1 (world children) and 5 (exterior sub-block) are inside a worldspace.
	public override IReadOnlySet<RecordType>? NotRequired(RecordType record, int groupType) =>
		record.Type == "CELL" && groupType is 1 or 5 ? LightingTemplate : null;

	// A scene action opens with a 2 byte ANAM holding its type, and closes with an empty one.
	public override int? UnionChoice(RecordType record, SubrecordFrame subrecord) =>
		record.Type == "SCEN" && subrecord.RecordType.Type == "ANAM" && subrecord.ContentLength == 2
			? BinaryPrimitives.ReadUInt16LittleEndian(subrecord.Content.Span)
			: null;
}
