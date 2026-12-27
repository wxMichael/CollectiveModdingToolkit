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
using System.Text;

namespace CollectiveModdingToolkit.Services;

/// <summary>Reads the tags of a SWF file.</summary>
internal static class Swf
{
	/// <summary>The file's tags, in order.</summary>
	/// <param name="swf">The whole file.</param>
	/// <param name="maxSize">The largest decompressed size accepted.</param>
	/// <exception cref="InvalidDataException">The file isn't a supported SWF.</exception>
	public static List<(int Code, ReadOnlyMemory<byte> Data)> ReadTags(byte[] swf, int maxSize)
	{
		var body = ReadBody(swf, maxSize);
		List<(int Code, ReadOnlyMemory<byte> Data)> tags = [];

		var position = (5 + 4 * (body[0] >> 3) + 7) / 8 + 4;
		while (position + 2 <= body.Length)
		{
			var header = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(position));
			position += 2;

			var code = header >> 6;
			var length = header & 0x3F;
			if (length == 0x3F)
			{
				length = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(position));
				position += 4;
			}

			if (code == 0) break;

			tags.Add((code, body.AsMemory(position, length)));
			position += length;
		}

		return tags;
	}

	/// <summary>Returns everything after the 8-byte file header, decompressed.</summary>
	private static byte[] ReadBody(byte[] swf, int maxSize)
	{
		if (swf.Length < 9) throw new InvalidDataException("Not a SWF file.");

		// uint8[3]  Signature
		// uint8     Version
		// uint32    File Length
		// bit[5+4N] Frame Size RECT
		// - bit[5]  Field Size (N)
		// - bit[N]  X-Min
		// - bit[N]  X-Max
		// - bit[N]  Y-Min
		// - bit[N]  Y-Max
		// uint16    Frame Rate
		// uint16    Frame Count

		// num_of_tags *
		// {
		// 	2 bytes (uint16) - tag type and length   // upper 10 bits - tag type
		// 		// lower 6 bits - tag length
		// 		x bytes - tag data
		// }

		var signature = Encoding.ASCII.GetString(swf, 0, 3);

		// Uncompressed
		if (signature is "FWS" or "GFX") return swf[8..];

		// ZWS (LZMA) isn't used by Fallout 4
		if (signature is not ("CWS" or "CFX")) throw new InvalidDataException("Not a supported SWF file.");

		var length = BinaryPrimitives.ReadUInt32LittleEndian(swf.AsSpan(4));
		if (length <= 8 || length > maxSize) throw new InvalidDataException("Invalid SWF length.");

		var body = new byte[length - 8];
		using ZLibStream zlib = new(new MemoryStream(swf, 8, swf.Length - 8), CompressionMode.Decompress);
		zlib.ReadExactly(body);
		return body;
	}
}
