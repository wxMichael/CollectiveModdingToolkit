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
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.ViewModels;

namespace CollectiveModdingToolkit.Views;

/// <summary>
///     Shows a DDS texture. Not modal, so the app stays usable and several can be open at once.
/// </summary>
public partial class TextureViewerWindow : Window
{
	// ReSharper disable once MemberCanBePrivate.Global
	public TextureViewerWindow()
	{
		InitializeComponent();
		KeyDown += (_, e) =>
		{
			if (e.Key == Key.Escape) Close();
		};
		Opened += async (_, _) =>
		{
			if (DataContext is TextureViewerViewModel viewModel) await viewModel.LoadAsync();
		};

		// Pixels are shown crisp when magnified, but smoothed when shrunk so large textures don't shimmer.
		TextureView.PropertyChanged += (_, e) =>
		{
			if (e.Property == BoundsProperty || e.Property == Image.SourceProperty) UpdateInterpolation();
		};
	}

	/// <summary>Opens a viewer for a texture. The app's other windows stay usable.</summary>
	/// <param name="owner">The window the viewer stays above and closes with. May be null.</param>
	/// <param name="source">The texture to show.</param>
	public static void Open(Window? owner, TextureSource source)
	{
		TextureViewerWindow window = new() { DataContext = new TextureViewerViewModel(source) };
		if (owner != null)
			window.Show(owner);
		else
			window.Show();
	}

	private void UpdateInterpolation()
	{
		if (TextureView.Source is not Bitmap bitmap || bitmap.PixelSize.Width == 0 || bitmap.PixelSize.Height == 0)
			return;

		var scale = Math.Min(TextureView.Bounds.Width / bitmap.PixelSize.Width,
			TextureView.Bounds.Height / bitmap.PixelSize.Height);
		RenderOptions.SetBitmapInterpolationMode(TextureView,
			scale > 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
	}
}
