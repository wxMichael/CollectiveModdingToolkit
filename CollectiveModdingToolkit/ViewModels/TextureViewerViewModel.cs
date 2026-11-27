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
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CollectiveModdingToolkit.Imaging;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CollectiveModdingToolkit.ViewModels;

/// <summary>One line of the texture's details.</summary>
public sealed record TextureDetail(string Label, string Value);

/// <summary>A mip level in the level list.</summary>
public sealed record MipChoice(int Index, string Label)
{
	public override string ToString() => Label;
}

/// <summary>
///     Shows one DDS texture: the image, which channel of it to look at, which mip level, and details of its format.
///     Reads the texture from wherever the <see cref="TextureSource" /> says, so any feature can show a texture.
/// </summary>
public sealed partial class TextureViewerViewModel(TextureSource source) : ViewModelBase
{
	private TextureImage? _image;
	private DecodedLevel? _level;
	private int _levelIndex;
	private bool _populating;

	/// <summary>Bumped for each request to show something, so a slow one finishing late is ignored.</summary>
	private int _request;

	public string Title { get; } = $"Texture - {source.Name}";

	public ObservableCollection<TextureDetail> Details { get; } = [];
	public ObservableCollection<MipChoice> Mips { get; } = [];

	[ObservableProperty] public partial bool IsLoading { get; private set; } = true;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	public partial string? ErrorMessage { get; private set; }

	[ObservableProperty] public partial Bitmap? Image { get; private set; }

	[ObservableProperty] public partial MipChoice? SelectedMip { get; set; }

	/// <summary>False when the texture declares no mip levels, as there is nothing to choose.</summary>
	[ObservableProperty]
	public partial bool CanChooseMip { get; private set; }

	[ObservableProperty] public partial bool HasRed { get; private set; }
	[ObservableProperty] public partial bool HasGreen { get; private set; }
	[ObservableProperty] public partial bool HasBlue { get; private set; }
	[ObservableProperty] public partial bool HasAlpha { get; private set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsColorSelected), nameof(IsRedSelected), nameof(IsGreenSelected),
		nameof(IsBlueSelected), nameof(IsAlphaSelected))]
	public partial ViewChannel SelectedChannel { get; private set; }

	public bool HasError => ErrorMessage != null;
	public bool IsColorSelected => SelectedChannel == ViewChannel.Color;
	public bool IsRedSelected => SelectedChannel == ViewChannel.Red;
	public bool IsGreenSelected => SelectedChannel == ViewChannel.Green;
	public bool IsBlueSelected => SelectedChannel == ViewChannel.Blue;
	public bool IsAlphaSelected => SelectedChannel == ViewChannel.Alpha;

	partial void OnSelectedMipChanged(MipChoice? value)
	{
		if (!_populating && value != null) _ = ShowAsync(value.Index, SelectedChannel);
	}

	/// <summary>Reads the texture and shows its largest mip level.</summary>
	public async Task LoadAsync()
	{
		var request = ++_request;
		IsLoading = true;
		ErrorMessage = null;
		try
		{
			var (image, level, bitmap) = await Task.Run<(TextureImage, DecodedLevel?, Bitmap?)>(() =>
			{
				var parsed = TextureImage.Parse(source.ReadAll());
				if (!parsed.CanDecode) return (parsed, null, null);

				var decoded = parsed.Decode(0);
				return (parsed, decoded, TextureBitmap.Create(decoded, ViewChannel.Color, parsed.Channels));
			});
			if (request != _request) return;

			_image = image;
			_level = level;
			_levelIndex = 0;
			Populate(image);
			Image = bitmap;
			if (!image.CanDecode)
				ErrorMessage = "This pixel format can't be previewed. The details of the texture are still shown.";
		}
		catch (Exception e) when (e is not OutOfMemoryException)
		{
			if (request != _request) return;

			ReportFailure(e, "show");
		}
		finally
		{
			if (request == _request) IsLoading = false;
		}
	}

	/// <summary>Fills in the channel buttons, level list and details once the header is known.</summary>
	private void Populate(TextureImage image)
	{
		var channels = image.Channels;
		HasRed = (channels & ChannelSet.Red) != 0;
		HasGreen = (channels & ChannelSet.Green) != 0;
		HasBlue = (channels & ChannelSet.Blue) != 0;
		HasAlpha = (channels & ChannelSet.Alpha) != 0;

		_populating = true;
		Mips.Clear();
		foreach (var mip in image.Levels)
			Mips.Add(new MipChoice(mip.Index,
				$"{mip.Index}: {mip.Width} x {mip.Height}{(mip.Index == 0 ? " (largest)" : "")}"));

		SelectedMip = Mips[0];
		_populating = false;
		CanChooseMip = image.Header.MipMapCount > 0;

		Details.Clear();
		foreach (var detail in Describe(image)) Details.Add(detail);
	}

	private IEnumerable<TextureDetail> Describe(TextureImage image)
	{
		var header = image.Header;
		yield return new TextureDetail("File", source.Name);
		yield return source.IsArchived
			? new TextureDetail("Archive", Path.GetFileName(source.FilePath))
			: new TextureDetail("Location", source.FilePath);
		if (source.InnerPath != null) yield return new TextureDetail("Path in archive", source.InnerPath);

		yield return new TextureDetail("Size", $"{header.Width} x {header.Height}");
		yield return new TextureDetail("Format", image.FormatName);
		yield return new TextureDetail("Header", header.HasExtendedHeader ? "DX10 extension" : "Legacy");
		yield return new TextureDetail("Channels", DescribeChannels(image.Channels));
		yield return new TextureDetail("Mip levels",
			header.MipMapCount == 0 ? "None declared" : header.MipMapCount.ToString());

		var kind = header.IsCubemap ? "Cubemap (first face shown)"
			: header.IsVolume ? "Volume (first slice shown)"
			: header.ArraySize > 1 ? $"Array of {header.ArraySize} (first shown)"
			: "2D";
		yield return new TextureDetail("Type", kind);
		yield return new TextureDetail("File size", $"{image.FileSize:N0} bytes");
		if (image.IsTruncated)
			yield return new TextureDetail("Warning",
				"The file ends before all of its pixel data. Missing data is shown black.");
	}

	private static string DescribeChannels(ChannelSet channels)
	{
		if (channels == ChannelSet.None) return "Unknown";

		List<string> names = [];
		if ((channels & ChannelSet.Red) != 0) names.Add("Red");
		if ((channels & ChannelSet.Green) != 0) names.Add("Green");
		if ((channels & ChannelSet.Blue) != 0) names.Add("Blue");
		if ((channels & ChannelSet.Alpha) != 0) names.Add("Alpha");
		return string.Join(", ", names);
	}

	[RelayCommand]
	private async Task SelectChannel(ViewChannel channel)
	{
		if (_image == null || channel == SelectedChannel) return;

		SelectedChannel = channel;
		await ShowAsync(_levelIndex, channel);
	}

	/// <summary>Decodes a level if it isn't the one already decoded, and shows it.</summary>
	private async Task ShowAsync(int levelIndex, ViewChannel channel)
	{
		if (_image is not { CanDecode: true } image) return;

		var request = ++_request;
		var current = levelIndex == _levelIndex ? _level : null;
		try
		{
			var (level, bitmap) = await Task.Run(() =>
			{
				var decoded = current ?? image.Decode(levelIndex);
				return (decoded, TextureBitmap.Create(decoded, channel, image.Channels));
			});
			if (request != _request) return;

			_level = level;
			_levelIndex = levelIndex;
			Image = bitmap;
			ErrorMessage = null;
		}
		catch (Exception e) when (e is not OutOfMemoryException)
		{
			if (request != _request) return;

			ReportFailure(e, $"show level {levelIndex} of");
		}
	}

	private void ReportFailure(Exception e, string action)
	{
		// Anything but a problem with the file itself is unexpected, so keep the details.
		if (e is not (IOException or InvalidDataException or UnauthorizedAccessException))
			Log.Warning($"Texture viewer: unable to {action} {source.Location}: {e}");

		ErrorMessage = e.Message;
	}
}
