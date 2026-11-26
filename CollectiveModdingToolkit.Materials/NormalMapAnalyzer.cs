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

namespace CollectiveModdingToolkit.Materials;

/// <summary>What <see cref="NormalMapAnalyzer" /> concluded about a normal map's red and green channels.</summary>
public enum NormalOrientation
{
	/// <summary>Too flat, too small, or too ambiguous to tell.</summary>
	Inconclusive,

	/// <summary>Red and green are consistent with a normal map baked from a surface.</summary>
	Consistent,

	/// <summary>Swapping red and green makes the map far more consistent, so they are probably swapped.</summary>
	Swapped,

	/// <summary>
	///     Probably swapped, and inverting the green channel after unswapping fits slightly better too. Much weaker
	///     evidence than the swap itself, so only a hint.
	/// </summary>
	SwappedMaybeInverted,
}

/// <summary>
///     Median curl of the slope field for each way of reading a normal map's red and green channels. Lower means the
///     slopes fit together better, i.e. the more likely that reading is correct.
/// </summary>
/// <param name="AsIs">Red as X, green as Y.</param>
/// <param name="Flipped">Green inverted.</param>
/// <param name="Swapped">Red and green exchanged.</param>
/// <param name="SwappedFlipped">Red and green exchanged, then the new green inverted.</param>
/// <param name="Samples">How many sloped pixels the medians are over.</param>
public readonly record struct NormalScores(float AsIs, float Flipped, float Swapped, float SwappedFlipped, int Samples);

/// <summary>
///     Detects normal maps whose red and green channels are swapped, without a reference file.
///     <para>
///         A normal map baked from a surface is "integrable": the slopes in X (from red) and Y (from green) fit together
///         like the slopes of a real height map, so their curl is close to zero. Swapping the channels breaks that. The
///         median curl is compared for each orientation, which tolerates UV seams and mirrored islands.
///     </para>
///     <para>
///         The swap is judged between the two families of readings (red/green as-is or swapped), so a map that is also
///         inverted is still recognized. Inversion on its own can't be detected reliably: a flipped green channel only
///         changes the curl through the surface's diagonal detail, so hard-surface maps look fine either way. It's only
///         offered as a hint on maps already found to be swapped. See docs/NORMAL-MAP-ORIENTATION.md.
///     </para>
/// </summary>
public static class NormalMapAnalyzer
{
	/// <summary>The smallest texture edge, in pixels, that gives a trustworthy answer.</summary>
	public const int MinEdge = 64;

	/// <summary>The edge, in pixels, past which a lower mip is worth reading instead.</summary>
	public const int PreferredMaxEdge = 512;

	/// <summary>Pixels that must be on a slope for a verdict. Flat areas carry no information.</summary>
	private const int MinSamples = 2000;

	/// <summary>How much lower the swapped readings' score must be than the as-is readings'.</summary>
	private const float SwapRatio = 0.5f;

	/// <summary>
	///     Added to both scores before comparing, so maps whose curl is nearly zero either way (grates, chessboards,
	///     animation sheets) don't give a verdict from rounding noise.
	/// </summary>
	private const float ScoreFloor = 0.005f;

	/// <summary>How much lower the inverted reading's score must be than the plain one's to hint at inversion.</summary>
	private const float InvertedRatio = 0.85f;

	/// <summary>Largest blue-channel reciprocal, so near-vertical slopes don't dominate.</summary>
	private const float MinZ = 0.2f;

	/// <summary>Channel values (0-255) within this far of 128 on both axes count as flat.</summary>
	private const int FlatThreshold = 12;

	/// <summary>The size of one mip level of a BC5 texture.</summary>
	public static long Bc5Size(int width, int height) => Math.Max(1L, (width + 3) / 4) * Math.Max(1L, (height + 3) / 4) * 16;

	/// <summary>
	///     Picks the mip to analyze: the largest one no wider than <see cref="PreferredMaxEdge" />, since the maths
	///     doesn't need full resolution. Null if the texture is too small or has no such mip.
	/// </summary>
	/// <param name="width">Width of mip 0.</param>
	/// <param name="height">Height of mip 0.</param>
	/// <param name="mipCount">Number of mips in the file.</param>
	public static (int Mip, int Width, int Height)? PickMip(int width, int height, int mipCount)
	{
		int w = width, h = height;
		for (var mip = 0; mip < Math.Max(1, mipCount); mip++)
		{
			if (Math.Max(w, h) <= PreferredMaxEdge)
				return Math.Min(w, h) >= MinEdge ? (mip, w, h) : null;

			w = Math.Max(1, w / 2);
			h = Math.Max(1, h / 2);
		}

		return null;
	}

	/// <summary>Decides the orientation of a BC5 (two-channel) normal map from one mip level's block data.</summary>
	/// <param name="blocks">The mip's BC5 blocks, 16 bytes per 4x4 pixels, red block first.</param>
	/// <param name="width">Width of the mip. Must be a multiple of 4.</param>
	/// <param name="height">Height of the mip. Must be a multiple of 4.</param>
	public static NormalOrientation Analyze(ReadOnlySpan<byte> blocks, int width, int height)
	{
		if (Measure(blocks, width, height) is not { } scores || scores.Samples < MinSamples)
			return NormalOrientation.Inconclusive;

		var plain = Math.Min(scores.AsIs, scores.Flipped) + ScoreFloor;
		var swapped = Math.Min(scores.Swapped, scores.SwappedFlipped) + ScoreFloor;
		if (swapped >= plain * SwapRatio) return NormalOrientation.Consistent;

		return scores.SwappedFlipped < scores.Swapped * InvertedRatio
			? NormalOrientation.SwappedMaybeInverted
			: NormalOrientation.Swapped;
	}

	/// <summary>Scores all four readings of a BC5 mip. Null if it's too small or its data is short.</summary>
	public static NormalScores? Measure(ReadOnlySpan<byte> blocks, int width, int height)
	{
		if (width < MinEdge || height < MinEdge || width % 4 != 0 || height % 4 != 0 ||
		    blocks.Length < Bc5Size(width, height))
			return null;

		var red = new byte[width * height];
		var green = new byte[width * height];
		Span<byte> palette = stackalloc byte[8];
		Span<byte> block = stackalloc byte[16];
		var blocksPerRow = width / 4;
		for (var by = 0; by < height / 4; by++)
		for (var bx = 0; bx < blocksPerRow; bx++)
		{
			var offset = (by * blocksPerRow + bx) * 16;
			for (var channel = 0; channel < 2; channel++)
			{
				DecodeBc4(blocks.Slice(offset + channel * 8, 8), palette, block);
				var target = channel == 0 ? red : green;
				for (var i = 0; i < 16; i++)
					target[(by * 4 + i / 4) * width + bx * 4 + i % 4] = block[i];
			}
		}

		var asIs = MedianCurl(red, green, width, height, false, false, out var samples);
		return new NormalScores(asIs, MedianCurl(red, green, width, height, false, true, out _),
			MedianCurl(red, green, width, height, true, false, out _),
			MedianCurl(red, green, width, height, true, true, out _), samples);
	}

	private static void DecodeBc4(ReadOnlySpan<byte> data, Span<byte> palette, Span<byte> pixels)
	{
		int a0 = data[0], a1 = data[1];
		palette[0] = (byte)a0;
		palette[1] = (byte)a1;
		if (a0 > a1)
			for (var i = 1; i < 7; i++)
				palette[i + 1] = (byte)(((7 - i) * a0 + i * a1) / 7);
		else
		{
			for (var i = 1; i < 5; i++)
				palette[i + 1] = (byte)(((5 - i) * a0 + i * a1) / 5);

			palette[6] = 0;
			palette[7] = 255;
		}

		var bits = 0UL;
		for (var i = 0; i < 6; i++) bits |= (ulong)data[2 + i] << (8 * i);

		for (var i = 0; i < 16; i++) pixels[i] = palette[(int)((bits >> (3 * i)) & 7)];
	}

	/// <summary>Median absolute curl of the slope field over the sloped pixels, sampling every other pixel.</summary>
	private static float MedianCurl(byte[] red, byte[] green, int width, int height, bool swap,
		bool flip, out int samples)
	{
		var values = new float[(width / 2) * (height / 2)];
		var count = 0;
		for (var y = 1; y < height - 1; y += 2)
		for (var x = 1; x < width - 1; x += 2)
		{
			var i = y * width + x;
			if (Math.Abs(red[i] - 128) + Math.Abs(green[i] - 128) < FlatThreshold) continue;

			// Curl of the slope field (p, q) is dp/dy - dq/dx.
			var dpdy = (Slope(red, green, i + width, swap, flip).P - Slope(red, green, i - width, swap, flip).P) / 2;
			var dqdx = (Slope(red, green, i + 1, swap, flip).Q - Slope(red, green, i - 1, swap, flip).Q) / 2;
			values[count++] = Math.Abs(dpdy - dqdx);
		}

		samples = count;
		if (count == 0) return float.MaxValue;

		var span = values.AsSpan(0, count);
		span.Sort();
		return span[count / 2];
	}

	/// <summary>The surface slope (p, q) a pixel's normal describes.</summary>
	private static (float P, float Q) Slope(byte[] red, byte[] green, int i, bool swap, bool flip)
	{
		var a = red[i] / 255f * 2 - 1;
		var b = green[i] / 255f * 2 - 1;
		if (swap) (a, b) = (b, a);

		if (flip) b = -b;

		var z = Math.Max(MathF.Sqrt(Math.Max(1 - a * a - b * b, 0f)), MinZ);
		return (-a / z, -b / z);
	}
}
