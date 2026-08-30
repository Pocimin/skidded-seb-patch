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
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.UserInterface.Contracts;

namespace SafeExamBrowser.Client.Operations
{
	internal class WindowGuardOperation : ClientOperation
	{
		private readonly ILogger logger;
		private readonly IWindowGuard guard;

		public WindowGuardOperation(ClientContext context, ILogger logger, IWindowGuard guard) : base(context)
		{
			this.logger = logger;
			this.guard = guard;
		}

		public override event StatusChangedEventHandler StatusChanged;

		public override OperationResult Perform()
		{
			// Non-kiosk fork: The window guard (which hides the application's windows from screen capture via
			// SetWindowDisplayAffinity) is always deactivated. The application behaves like a normal desktop
			// application whose windows can be captured, recorded or screenshotted like any other window.
			logger.Info("Deactivating window guard (disabled in this non-kiosk build)...");
			StatusChanged?.Invoke(TextKey.OperationStatus_InitializeWindowGuard);

			guard.Deactivate();

			return OperationResult.Success;
		}

		public override OperationResult Revert()
		{
			return OperationResult.Success;
		}
	}
}
