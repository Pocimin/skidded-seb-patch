/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using SafeExamBrowser.Client.Contracts;
using SafeExamBrowser.I18n.Contracts;
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.Monitoring.Contracts.Display;
using SafeExamBrowser.Monitoring.Contracts.System;
using SafeExamBrowser.UserInterface.Contracts.Shell;
using SafeExamBrowser.UserInterface.Contracts.Windows.Data;

namespace SafeExamBrowser.Client.Responsibilities
{
	/// <summary>
	/// Non-kiosk fork: This responsibility no longer performs any operating system lockdown. Specifically, it does
	/// not terminate Windows explorer when it is (re)started, it does not show a lock screen when sticky keys,
	/// ease of access, cursor or session changes are detected, and it does not monitor or revert any accessibility
	/// configuration. Only the application's own shell windows (taskbar / action center) are re-layouted when the
	/// display configuration changes. Application switching and window management follow standard operating system
	/// behavior at all times.
	/// </summary>
	internal class MonitoringResponsibility : ClientResponsibility
	{
		private readonly IActionCenter actionCenter;
		private readonly IDisplayMonitor displayMonitor;
		private readonly ISystemSentinel sentinel;
		private readonly ITaskbar taskbar;
		private readonly IText text;

		public MonitoringResponsibility(
			IActionCenter actionCenter,
			ClientContext context,
			IDisplayMonitor displayMonitor,
			ILogger logger,
			ISystemSentinel sentinel,
			ITaskbar taskbar,
			IText text) : base(context, logger)
		{
			this.actionCenter = actionCenter;
			this.displayMonitor = displayMonitor;
			this.sentinel = sentinel;
			this.taskbar = taskbar;
			this.text = text;
		}

		public override void Assume(ClientTask task)
		{
			switch (task)
			{
				case ClientTask.DeregisterEvents:
					DeregisterEvents();
					break;
				case ClientTask.PrepareShutdown_Wave2:
					StopMonitoring();
					break;
				case ClientTask.RegisterEvents:
					RegisterEvents();
					break;
				case ClientTask.StartMonitoring:
					StartMonitoring();
					break;
			}
		}

		private void DeregisterEvents()
		{
			displayMonitor.DisplayChanged -= DisplayMonitor_DisplaySettingsChanged;
		}

		private void StopMonitoring()
		{
			// Non-kiosk fork: No system monitoring was started. The call is retained to cleanly unwind any
			// dormant subscriptions of the sentinel components.
			sentinel.StopMonitoring();
		}

		private void RegisterEvents()
		{
			// Non-kiosk fork: Only display changes are observed, in order to re-layout the application's own
			// shell windows. Explorer monitoring and the sticky keys / ease of access / cursor / session change
			// lock screens of the original kiosk build have been removed.
			displayMonitor.DisplayChanged += DisplayMonitor_DisplaySettingsChanged;
		}

		private void StartMonitoring()
		{
			// Non-kiosk fork: No operating system state is monitored or enforced. Sticky keys, ease of access,
			// cursor configuration and user session changes are not intercepted, and no lock screen is shown for
			// them. The user keeps full control over the operating system at all times.
			Logger.Info("System monitoring (sticky keys, ease of access, cursors, session changes) is disabled in this non-kiosk build.");
		}

		private void DisplayMonitor_DisplaySettingsChanged()
		{
			// Non-kiosk fork: The operating system's working area is not modified - only the application's own
			// shell windows (taskbar and action center) are re-initialized so they follow a display change.
			Logger.Info("Re-initializing application shell after display change...");
			actionCenter.InitializeBounds();
			Context.LockScreen?.InitializeBounds();
			taskbar.InitializeBounds();
			Logger.Info("Application shell successfully re-initialized.");

			if (!displayMonitor.ValidateConfiguration(Settings.Display).IsAllowed)
			{
				var continueOption = new LockScreenOption { Text = text.Get(TextKey.LockScreen_DisplayConfigurationContinueOption) };
				var terminateOption = new LockScreenOption { Text = text.Get(TextKey.LockScreen_DisplayConfigurationTerminateOption) };
				var message = text.Get(TextKey.LockScreen_DisplayConfigurationMessage);
				var title = text.Get(TextKey.LockScreen_Title);
				var result = ShowLockScreen(message, title, new[] { continueOption, terminateOption });

				if (result.OptionId == terminateOption.Id)
				{
					Logger.Info("Attempting to shutdown as requested by the user...");
					TryRequestShutdown();
				}
			}
		}
	}
}
