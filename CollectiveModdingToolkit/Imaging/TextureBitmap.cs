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

using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace CollectiveModdingToolkit.Imaging;

/// <summary>What part of a texture to show.</summary>
public enum ViewChannel
{
	/// <summary>Red, green and blue together. Alpha is not shown.</summary>
	Color,
	Red,
	Green,
	Blue,
	Alpha,
}

/// <summary>Turns decoded texture levels into bitmaps.</summary>
internal static class TextureBitmap
{
	/// <summary>Creates an opaque bitmap of a level, showing the chosen channel.</summary>
	/// <param name="level">The decoded level.</param>
	/// <param name="channel">What to show. A single channel is shown as gray.</param>
	/// <param name="present">The channels the texture stores. A texture with only one shows that as gray.</param>
	public static WriteableBitmap Create(DecodedLevel level, ViewChannel channel, ChannelSet present)
	{
		var width = level.Width;
		var height = level.Height;
		var rgba = level.Rgba;
		var bgra = new byte[width * height * 4];

		// A texture of one channel has nothing to show in color, so it's shown as gray.
		var gray = channel switch
		{
			ViewChannel.Red => 0,
			ViewChannel.Green => 1,
			ViewChannel.Blue => 2,
			ViewChannel.Alpha => 3,
			_ => present == ChannelSet.Red ? 0 : present == ChannelSet.Alpha ? 3 : -1,
		};

		for (var i = 0; i < width * height; i++)
		{
			var s = i * 4;
			if (gray >= 0)
			{
				var v = rgba[s + gray];
				bgra[s] = bgra[s + 1] = bgra[s + 2] = v;
			}
			else
			{
				bgra[s] = rgba[s + 2];
				bgra[s + 1] = rgba[s + 1];
				bgra[s + 2] = rgba[s];
			}

			bgra[s + 3] = 255;
		}

		WriteableBitmap bitmap = new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888,
			AlphaFormat.Opaque);
		using var frame = bitmap.Lock();
		var rowLength = width * 4;
		for (var y = 0; y < height; y++)
			Marshal.Copy(bgra, y * rowLength, frame.Address + y * frame.RowBytes, rowLength);

		return bitmap;
	}
}
