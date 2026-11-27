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
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using CollectiveModdingToolkit.Models.FileTypes;

namespace CollectiveModdingToolkit.Imaging;

/// <summary>The color channels a texture stores.</summary>
[Flags]
internal enum ChannelSet
{
	None = 0,
	Red = 1,
	Green = 2,
	Blue = 4,
	Alpha = 8,
	Rgb = Red | Green | Blue,
	All = Rgb | Alpha,
}

/// <summary>One mip level of a texture.</summary>
internal readonly record struct MipLevel(int Index, int Width, int Height);

/// <summary>A decoded mip level, as 8-bit RGBA (not premultiplied). Channels the texture lacks are 0, or 255 for alpha.</summary>
internal sealed class DecodedLevel(int width, int height, byte[] rgba)
{
	public int Width { get; } = width;
	public int Height { get; } = height;
	public byte[] Rgba { get; } = rgba;
}

/// <summary>
///     A DDS texture held in memory, with its mip levels laid out so any one can be decoded to pixels. Handles
///     block-compressed (BC1-BC7) and common uncompressed formats, for both legacy and DX10 headers. Only the first
///     face of a cubemap, slice of an array, or slice of a volume is shown.
/// </summary>
internal sealed class TextureImage
{
	/// <summary>The most pixels a level may have to be decoded, to keep memory use sane.</summary>
	private const long MaxPixels = 1L << 27;

	private readonly PixelEncoding? _encoding;

	private readonly byte[] _file;
	private readonly long[] _offsets;

	private TextureImage(byte[] file, DDS header, PixelEncoding? encoding, string formatName, ChannelSet channels,
		MipLevel[] levels, long[] offsets, bool truncated)
	{
		_file = file;
		Header = header;
		_encoding = encoding;
		FormatName = formatName;
		Channels = channels;
		Levels = levels;
		_offsets = offsets;
		IsTruncated = truncated;
	}

	public DDS Header { get; }

	/// <summary>Describes the pixel format, e.g. "BC7_UNORM (DXGI 98)".</summary>
	public string FormatName { get; }

	/// <summary>The channels the format stores. Empty if the format isn't supported.</summary>
	public ChannelSet Channels { get; }

	/// <summary>The mip levels whose data starts inside the file, largest first.</summary>
	public IReadOnlyList<MipLevel> Levels { get; }

	/// <summary>True if the file ends before all the pixel data the header describes.</summary>
	public bool IsTruncated { get; }

	/// <summary>Size of the file.</summary>
	public long FileSize => _file.Length;

	/// <summary>False if the pixel format isn't one that can be decoded.</summary>
	public bool CanDecode => _encoding != null;

	private static byte FloatToByte(float value) =>
		float.IsNaN(value) ? (byte)0 : (byte)(Math.Clamp(value, 0f, 1f) * 255f + 0.5f);

	/// <summary>Reads a DDS file from memory.</summary>
	/// <exception cref="InvalidDataException">It isn't a usable DDS file.</exception>
	public static TextureImage Parse(byte[] file)
	{
		DDS dds = new("texture.dds", string.Empty, null);
		dds.ReadHeader(file);
		if (dds.IsReadable != true) throw new InvalidDataException("The file doesn't have a valid DDS header.");
		if (dds.Width == 0 || dds.Height == 0)
			throw new InvalidDataException("The texture has a width or height of 0.");

		var encoding = PixelEncoding.For(dds, out var formatName);
		var channels = encoding?.Channels ?? ChannelSet.None;

		var full = BitOperations.Log2(Math.Max(dds.Width, dds.Height)) + 1;
		var count = Math.Clamp((int)Math.Max(1, dds.MipMapCount), 1, full);
		var dataLength = file.Length - dds.DataOffset;

		List<MipLevel> levels = [];
		List<long> offsets = [];
		long offset = 0;
		var truncated = false;
		for (var i = 0; i < count && offset < dataLength; i++)
		{
			var w = (int)Math.Max(1, dds.Width >> i);
			var h = (int)Math.Max(1, dds.Height >> i);
			levels.Add(new MipLevel(i, w, h));
			offsets.Add(dds.DataOffset + offset);

			if (encoding == null) break;

			var depth = dds.IsVolume ? Math.Max(1, dds.Depth >> i) : 1;
			offset += encoding.LevelSize(w, h) * depth;
		}

		if (levels.Count == 0) throw new InvalidDataException("The texture has no pixel data.");

		if (encoding != null)
			truncated = offset > dataLength || levels.Count < count;

		return new TextureImage(file, dds, encoding, formatName, channels, [.. levels], [.. offsets], truncated);
	}

	/// <summary>Decodes one mip level.</summary>
	/// <exception cref="InvalidDataException">The format isn't supported, or the level is too big.</exception>
	public DecodedLevel Decode(int level)
	{
		if (_encoding == null) throw new InvalidDataException("This pixel format can't be previewed.");

		var mip = Levels[level];
		if ((long)mip.Width * mip.Height > MaxPixels)
			throw new InvalidDataException("This mip level is too large to preview. Choose a smaller one.");

		var size = _encoding.LevelSize(mip.Width, mip.Height);
		var offset = _offsets[level];

		// A truncated file is zero-filled so what's there can still be seen.
		var available = (int)Math.Max(0, Math.Min(size, _file.Length - offset));
		var data = new byte[size];
		Buffer.BlockCopy(_file, (int)offset, data, 0, available);

		return new DecodedLevel(mip.Width, mip.Height, _encoding.Decode(data, mip.Width, mip.Height));
	}

	/// <summary>How a texture's pixels are stored, and how to turn them into RGBA.</summary>
	private sealed class PixelEncoding
	{
		private readonly int _blockBytes;
		private readonly int _bytesPerPixel;
		private readonly CompressionFormat _compression;
		private readonly RawChannel[] _raw = [];

		private PixelEncoding(ChannelSet channels, CompressionFormat compression, int blockBytes)
		{
			Channels = channels;
			_compression = compression;
			_blockBytes = blockBytes;
		}

		private PixelEncoding(RawChannel[] raw, int bytesPerPixel)
		{
			_raw = raw;
			_bytesPerPixel = bytesPerPixel;
			for (var i = 0; i < 4; i++)
				if (raw[i].Kind != RawKind.None)
					Channels |= (ChannelSet)(1 << i);
		}

		public ChannelSet Channels { get; }

		/// <summary>Size in bytes of one surface of a mip level.</summary>
		public long LevelSize(int width, int height) =>
			_blockBytes > 0
				? (long)Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * _blockBytes
				: (long)width * height * _bytesPerPixel;

		public byte[] Decode(byte[] data, int width, int height) =>
			_blockBytes > 0 ? DecodeBlocks(data, width, height) : DecodeRaw(data, width, height);

		private byte[] DecodeBlocks(byte[] data, int width, int height)
		{
			BcDecoder decoder = new();
			var rgba = new byte[width * height * 4];

			if (_compression is CompressionFormat.Bc6S or CompressionFormat.Bc6U)
			{
				var pixels = decoder.DecodeRawHdr(data, width, height, _compression);
				for (var i = 0; i < pixels.Length; i++)
				{
					rgba[i * 4] = FloatToByte(pixels[i].r);
					rgba[i * 4 + 1] = FloatToByte(pixels[i].g);
					rgba[i * 4 + 2] = FloatToByte(pixels[i].b);
					rgba[i * 4 + 3] = 255;
				}

				return rgba;
			}

			var colors = decoder.DecodeRaw(data, width, height, _compression);
			var hasG = (Channels & ChannelSet.Green) != 0;
			var hasB = (Channels & ChannelSet.Blue) != 0;
			var hasA = (Channels & ChannelSet.Alpha) != 0;
			for (var i = 0; i < colors.Length; i++)
			{
				rgba[i * 4] = colors[i].r;
				rgba[i * 4 + 1] = hasG ? colors[i].g : (byte)0;
				rgba[i * 4 + 2] = hasB ? colors[i].b : (byte)0;
				rgba[i * 4 + 3] = hasA ? colors[i].a : (byte)255;
			}

			return rgba;
		}

		private byte[] DecodeRaw(byte[] data, int width, int height)
		{
			var rgba = new byte[width * height * 4];
			var rowBytes = width * _bytesPerPixel;
			Parallel.For(0, height, y =>
			{
				var row = data.AsSpan(y * rowBytes, rowBytes);
				var output = rgba.AsSpan(y * width * 4, width * 4);
				for (var x = 0; x < width; x++)
				{
					var pixel = row.Slice(x * _bytesPerPixel, _bytesPerPixel);
					ulong bits = 0;
					for (var b = 0; b < Math.Min(8, _bytesPerPixel); b++) bits |= (ulong)pixel[b] << (8 * b);

					for (var c = 0; c < 4; c++)
						output[x * 4 + c] = _raw[c].Read(pixel, bits, c == 3 ? (byte)255 : (byte)0);
				}
			});
			return rgba;
		}

		/// <summary>Finds how the texture stores its pixels, or null if it isn't supported.</summary>
		public static PixelEncoding? For(DDS dds, out string name)
		{
			if (dds.DxgiFormat is { } dxgi) return ForDxgi(dxgi, out name);

			var flags = dds.PixelFormatFlags;
			if ((flags & 0x4) != 0) return ForFourCC(dds.FourCC, out name);

			return ForMasks(dds, out name);
		}

		private static PixelEncoding? ForDxgi(uint format, out string name)
		{
			name = Enum.IsDefined((DXGI_FORMAT)format) ? $"{(DXGI_FORMAT)format} (DXGI {format})" : $"DXGI {format}";
			const ChannelSet rgb = ChannelSet.Rgb;
			switch (format)
			{
				case 70 or 71 or 72: return new PixelEncoding(rgb, CompressionFormat.Bc1, 8);
				case 73 or 74 or 75: return new PixelEncoding(ChannelSet.All, CompressionFormat.Bc2, 16);
				case 76 or 77 or 78: return new PixelEncoding(ChannelSet.All, CompressionFormat.Bc3, 16);
				case 79 or 80: return new PixelEncoding(ChannelSet.Red, CompressionFormat.Bc4, 8);
				case 82 or 83:
					return new PixelEncoding(ChannelSet.Red | ChannelSet.Green, CompressionFormat.Bc5, 16);
				case 95: return new PixelEncoding(rgb, CompressionFormat.Bc6U, 16);
				case 96: return new PixelEncoding(rgb, CompressionFormat.Bc6S, 16);
				case 97 or 98 or 99: return new PixelEncoding(ChannelSet.All, CompressionFormat.Bc7, 16);
			}

			var r8 = RawChannel.Unorm(0, 8);
			var none = RawChannel.None;
			RawChannel[]? channels;
			int bytes;
			switch (format)
			{
				case 2:
					(channels, bytes) = (
						[RawChannel.Float32(0), RawChannel.Float32(32), RawChannel.Float32(64), RawChannel.Float32(96)],
						16);
					break;
				case 10:
					(channels, bytes) = (
						[RawChannel.Float16(0), RawChannel.Float16(16), RawChannel.Float16(32), RawChannel.Float16(48)],
						8);
					break;
				case 11:
					(channels, bytes) = (
					[
						RawChannel.Unorm(0, 16), RawChannel.Unorm(16, 16), RawChannel.Unorm(32, 16),
						RawChannel.Unorm(48, 16),
					], 8);
					break;
				case 24:
					(channels, bytes) = (
					[
						RawChannel.Unorm(0, 10), RawChannel.Unorm(10, 10), RawChannel.Unorm(20, 10),
						RawChannel.Unorm(30, 2),
					], 4);
					break;
				case 28 or 29:
					(channels, bytes) = ([r8, RawChannel.Unorm(8, 8), RawChannel.Unorm(16, 8), RawChannel.Unorm(24, 8)],
						4);
					break;
				case 34:
					(channels, bytes) = ([RawChannel.Float16(0), RawChannel.Float16(16), none, none], 4);
					break;
				case 35:
					(channels, bytes) = ([RawChannel.Unorm(0, 16), RawChannel.Unorm(16, 16), none, none], 4);
					break;
				case 41:
					(channels, bytes) = ([RawChannel.Float32(0), none, none, none], 4);
					break;
				case 49:
					(channels, bytes) = ([r8, RawChannel.Unorm(8, 8), none, none], 2);
					break;
				case 54:
					(channels, bytes) = ([RawChannel.Float16(0), none, none, none], 2);
					break;
				case 56:
					(channels, bytes) = ([RawChannel.Unorm(0, 16), none, none, none], 2);
					break;
				case 61:
					(channels, bytes) = ([r8, none, none, none], 1);
					break;
				case 65:
					(channels, bytes) = ([none, none, none, r8], 1);
					break;
				case 85:
					(channels, bytes) = (
						[RawChannel.Unorm(11, 5), RawChannel.Unorm(5, 6), RawChannel.Unorm(0, 5), none], 2);
					break;
				case 86:
					(channels, bytes) = (
					[
						RawChannel.Unorm(10, 5), RawChannel.Unorm(5, 5), RawChannel.Unorm(0, 5),
						RawChannel.Unorm(15, 1),
					], 2);
					break;
				case 87 or 91:
					(channels, bytes) = ([RawChannel.Unorm(16, 8), RawChannel.Unorm(8, 8), r8, RawChannel.Unorm(24, 8)],
						4);
					break;
				case 88 or 93:
					(channels, bytes) = ([RawChannel.Unorm(16, 8), RawChannel.Unorm(8, 8), r8, none], 4);
					break;
				case 115:
					(channels, bytes) = (
					[
						RawChannel.Unorm(8, 4), RawChannel.Unorm(4, 4), RawChannel.Unorm(0, 4), RawChannel.Unorm(12, 4),
					], 2);
					break;
				default:
					return null;
			}

			return new PixelEncoding(channels, bytes);
		}

		private static PixelEncoding? ForFourCC(uint fourCC, out string name)
		{
			name = fourCC >= 0x20202020 ? FourCCText(fourCC) : $"D3DFMT {fourCC}";
			var none = RawChannel.None;
			switch (fourCC)
			{
				case 0x31545844: return new PixelEncoding(ChannelSet.Rgb, CompressionFormat.Bc1, 8); // DXT1
				case 0x32545844 or 0x33545844:
					return new PixelEncoding(ChannelSet.All, CompressionFormat.Bc2, 16); // DXT2/3
				case 0x34545844 or 0x35545844:
					return new PixelEncoding(ChannelSet.All, CompressionFormat.Bc3, 16); // DXT4/5
				case 0x31495441 or 0x55344342:
					return new PixelEncoding(ChannelSet.Red, CompressionFormat.Bc4, 8); // ATI1, BC4U
				case 0x32495441 or 0x55354342: // ATI2, BC5U
					return new PixelEncoding(ChannelSet.Red | ChannelSet.Green, CompressionFormat.Bc5, 16);
				case 36: // A16B16G16R16
					return new PixelEncoding(
					[
						RawChannel.Unorm(0, 16), RawChannel.Unorm(16, 16), RawChannel.Unorm(32, 16),
						RawChannel.Unorm(48, 16),
					], 8);
				case 111: return new PixelEncoding([RawChannel.Float16(0), none, none, none], 2);
				case 112: return new PixelEncoding([RawChannel.Float16(0), RawChannel.Float16(16), none, none], 4);
				case 113:
					return new PixelEncoding(
						[RawChannel.Float16(0), RawChannel.Float16(16), RawChannel.Float16(32), RawChannel.Float16(48)],
						8);
				case 114: return new PixelEncoding([RawChannel.Float32(0), none, none, none], 4);
				case 116:
					return new PixelEncoding(
						[RawChannel.Float32(0), RawChannel.Float32(32), RawChannel.Float32(64), RawChannel.Float32(96)],
						16);
				default: return null;
			}
		}

		private static string FourCCText(uint fourCC)
		{
			Span<char> text = stackalloc char[4];
			for (var i = 0; i < 4; i++)
			{
				var c = (char)((fourCC >> (8 * i)) & 0xFF);
				text[i] = c is >= ' ' and < (char)127 ? c : '?';
			}

			return new string(text);
		}

		/// <summary>Uncompressed formats described by channel masks.</summary>
		private static PixelEncoding? ForMasks(DDS dds, out string name)
		{
			const uint alphaPixels = 0x1, alphaOnly = 0x2, rgb = 0x40, luminance = 0x20000;
			var flags = dds.PixelFormatFlags;
			var bits = (int)dds.RGBBitCount;
			var (r, g, b, a) = dds.ChannelMasks;
			name = $"Uncompressed {bits}-bit";

			if (bits is not (8 or 16 or 24 or 32)) return null;

			var none = RawChannel.None;
			RawChannel[] channels;
			if ((flags & rgb) != 0)
			{
				channels =
				[
					RawChannel.FromMask(r), RawChannel.FromMask(g), RawChannel.FromMask(b),
					(flags & alphaPixels) != 0 ? RawChannel.FromMask(a) : none,
				];
				name += (flags & alphaPixels) != 0 ? " RGBA" : " RGB";
			}
			else if ((flags & luminance) != 0)
			{
				channels =
				[
					RawChannel.FromMask(r), none, none, (flags & alphaPixels) != 0 ? RawChannel.FromMask(a) : none,
				];
				name += (flags & alphaPixels) != 0 ? " luminance + alpha" : " luminance";
			}
			else if ((flags & (alphaOnly | alphaPixels)) != 0)
			{
				channels = [none, none, none, RawChannel.FromMask(a)];
				name += " alpha";
			}
			else
			{
				return null;
			}

			return new PixelEncoding(channels, bits / 8);
		}
	}

	private enum RawKind
	{
		None,
		Unorm,
		Float16,
		Float32,
	}

	/// <summary>Where a channel is within a pixel and how it's stored.</summary>
	private readonly record struct RawChannel(RawKind Kind, int BitOffset, int Bits)
	{
		public static RawChannel None => default;

		public static RawChannel Unorm(int offset, int bits) => new(RawKind.Unorm, offset, bits);
		public static RawChannel Float16(int offset) => new(RawKind.Float16, offset, 16);
		public static RawChannel Float32(int offset) => new(RawKind.Float32, offset, 32);

		public static RawChannel FromMask(uint mask)
		{
			if (mask == 0) return None;

			var shift = BitOperations.TrailingZeroCount(mask);
			return Unorm(shift, BitOperations.PopCount(mask >> shift));
		}

		/// <summary>Reads the channel as 8 bits. <paramref name="bits" /> is the pixel's first 8 bytes.</summary>
		public byte Read(ReadOnlySpan<byte> pixel, ulong bits, byte missing)
		{
			switch (Kind)
			{
				case RawKind.Unorm:
					var max = (1UL << Bits) - 1;
					var value = (bits >> BitOffset) & max;
					return (byte)((value * 255 + max / 2) / max);
				case RawKind.Float16:
					return FloatToByte((float)BitConverter.ToHalf(pixel[(BitOffset / 8)..]));
				case RawKind.Float32:
					return FloatToByte(BitConverter.ToSingle(pixel[(BitOffset / 8)..]));
				default:
					return missing;
			}
		}
	}
}
