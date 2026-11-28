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

using CollectiveModdingToolkit.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CollectiveModdingToolkit.ViewModels;

public sealed partial class SettingsViewModel(IShellService shell, UpdateViewModel update) : ViewModelBase
{
	public const int ScannerSection = 1;

	/// <summary>Design-time only.</summary>
	public SettingsViewModel() : this(new ShellService(), new UpdateViewModel())
	{
	}

	public static AppSettings Settings => AppSettings.Current;

	public UpdateViewModel Update { get; } = update;

	/// <summary>Index of the selected sub-tab. 0 is General, 1 is Scanner.</summary>
	[ObservableProperty]
	public partial int SelectedSection { get; set; }

	[RelayCommand]
	private void ShowLogFile() => shell.Reveal(AppPaths.LogFile);

	[RelayCommand]
	private void ShowSettingsFile() => shell.Reveal(AppPaths.SettingsFile);
}
