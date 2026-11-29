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
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
	private bool _fit = true;
	private Vector _panOrigin;
	private Point _panStart;
	private bool _panning;
	private bool _updatingSlider;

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
			if (e.Property == Image.SourceProperty) ApplyZoom();
		};
		TextureScroll.PropertyChanged += (_, e) =>
		{
			if (_fit && e.Property == BoundsProperty) ApplyZoom();
		};
		ZoomSlider.PropertyChanged += (_, e) =>
		{
			if (_updatingSlider || e.Property != RangeBase.ValueProperty) return;

			_fit = false;
			ApplyZoom();
		};
		ActualSizeButton.Click += (_, _) =>
		{
			_fit = false;
			ZoomSlider.Value = 100;
			ApplyZoom();
		};
		FitButton.Click += (_, _) =>
		{
			_fit = true;
			ApplyZoom();
		};
		TextureScroll.PointerPressed += (_, e) =>
		{
			if (!e.GetCurrentPoint(TextureScroll).Properties.IsLeftButtonPressed) return;

			_panning = true;
			_panStart = e.GetPosition(TextureScroll);
			_panOrigin = TextureScroll.Offset;
			e.Pointer.Capture(TextureScroll);
		};
		TextureScroll.PointerMoved += (_, e) =>
		{
			if (!_panning) return;

			var delta = e.GetPosition(TextureScroll) - _panStart;
			TextureScroll.Offset = new Vector(_panOrigin.X - delta.X, _panOrigin.Y - delta.Y);
		};
		TextureScroll.PointerReleased += (_, e) => EndPan(e.Pointer);
		TextureScroll.PointerCaptureLost += (_, _) => _panning = false;
		ApplyZoom();
	}

	private void EndPan(IPointer pointer)
	{
		if (!_panning) return;

		_panning = false;
		pointer.Capture(null);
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

	/// <summary>Sizes the image to the fit scale or the slider's percentage, and keeps the slider and label in step.</summary>
	private void ApplyZoom()
	{
		if (TextureView.Source is not Bitmap { PixelSize: { Width: > 0, Height: > 0 } } bitmap)
		{
			ZoomText.Text = "";
			return;
		}

		double scale;
		if (_fit)
		{
			var viewport = TextureScroll.Bounds;
			if (viewport.Width < 1 || viewport.Height < 1) return;

			scale = Math.Min(Math.Floor(viewport.Width) / bitmap.PixelSize.Width,
				Math.Floor(viewport.Height) / bitmap.PixelSize.Height);
			_updatingSlider = true;
			ZoomSlider.Value = Math.Clamp(scale * 100, ZoomSlider.Minimum, ZoomSlider.Maximum);
			_updatingSlider = false;
		}
		else
		{
			scale = ZoomSlider.Value / 100;
		}

		ZoomText.Text = $"{scale:P0}";
		TextureView.Width = bitmap.PixelSize.Width * scale;
		TextureView.Height = bitmap.PixelSize.Height * scale;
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
