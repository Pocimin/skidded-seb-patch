/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using SafeExamBrowser.Monitoring.Contracts.Display.Events;
using SafeExamBrowser.Settings.Monitoring;

namespace SafeExamBrowser.Monitoring.Contracts.Display
{
	/// <summary>
	/// Non-kiosk fork: Monitors the displays of the computer for changes and provides access to display-related
	/// functionality. The global working area and the wallpaper are never modified.
	/// </summary>
	public interface IDisplayMonitor
	{
		/// <summary>
		/// Event fired when the primary display or its settings have changed.
		/// </summary>
		event DisplayChangedEventHandler DisplayChanged;

		/// <summary>
		/// Non-kiosk fork: No-op regarding the operating system - the working area and wallpaper are left untouched.
		/// Retained for API compatibility.
		/// </summary>
		void InitializePrimaryDisplay(int taskbarHeight);

		/// <summary>
		/// Non-kiosk fork: No-op, as no display-related operating system state is ever modified.
		/// </summary>
		void ResetPrimaryDisplay();

		/// <summary>
		/// Starts monitoring for display changes, i.e. display changes will trigger the <c>DisplaySettingsChanged</c> event.
		/// </summary>
		void StartMonitoringDisplayChanges();

		/// <summary>
		/// Stops monitoring for display changes.
		/// </summary>
		void StopMonitoringDisplayChanges();

		/// <summary>
		/// Validates the currently active display configuration according to the given settings.
		/// </summary>
		ValidationResult ValidateConfiguration(DisplaySettings settings);
	}
}
