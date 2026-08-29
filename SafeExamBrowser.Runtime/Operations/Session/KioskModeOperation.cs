/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using SafeExamBrowser.Core.Contracts.OperationModel;
using SafeExamBrowser.Core.Contracts.OperationModel.Events;
using SafeExamBrowser.I18n.Contracts;

namespace SafeExamBrowser.Runtime.Operations.Session
{
	/// <summary>
	/// Non-kiosk fork: The kiosk mode operation is a no-op. Regardless of the configured <c>KioskMode</c>, no
	/// custom Windows desktop is created and the Windows explorer shell is never terminated or restarted. The
	/// application runs on the user's default desktop alongside all other applications, and standard operating
	/// system window management (taskbar, Alt+Tab, virtual desktops, ...) is preserved at all times.
	/// </summary>
	internal class KioskModeOperation : SessionOperation
	{
		public override event StatusChangedEventHandler StatusChanged;

		public KioskModeOperation(Dependencies dependencies) : base(dependencies)
		{
		}

		public override OperationResult Perform()
		{
			// Non-kiosk fork: Kiosk mode is disabled. Neither 'CreateNewDesktop' nor 'DisableExplorerShell' is
			// ever carried out, so the user's desktop, taskbar and shell remain untouched.
			Logger.Info("Kiosk mode is disabled in this non-kiosk build. The Windows shell and desktop are left untouched.");
			StatusChanged?.Invoke(TextKey.OperationStatus_InitializeKioskMode);

			return OperationResult.Success;
		}

		public override OperationResult Repeat()
		{
			// Non-kiosk fork: Nothing was initialized, nothing to re-initialize.
			Logger.Info("Kiosk mode is disabled in this non-kiosk build. Skipping re-initialization.");
			StatusChanged?.Invoke(TextKey.OperationStatus_InitializeKioskMode);

			return OperationResult.Success;
		}

		public override OperationResult Revert()
		{
			// Non-kiosk fork: Nothing was modified, nothing to revert.
			Logger.Info("Kiosk mode is disabled in this non-kiosk build. Nothing to revert.");
			StatusChanged?.Invoke(TextKey.OperationStatus_RevertKioskMode);

			return OperationResult.Success;
		}
	}
}
