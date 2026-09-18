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
using SafeExamBrowser.Monitoring.Contracts.Mouse;

namespace SafeExamBrowser.Client.Operations
{
	internal class MouseInterceptorOperation : ClientOperation
	{
		private readonly ILogger logger;
		private readonly IMouseInterceptor mouseInterceptor;

		public override event StatusChangedEventHandler StatusChanged;

		public MouseInterceptorOperation(ClientContext context, ILogger logger, IMouseInterceptor mouseInterceptor) : base(context)
		{
			this.logger = logger;
			this.mouseInterceptor = mouseInterceptor;
		}

		public override OperationResult Perform()
		{
			// Non-kiosk fork: The hook is installed but only blocks input while the session is locked (Ctrl+/ to toggle).
			logger.Info("Activating mouse hook (input only blocked while locked)...");
			StatusChanged?.Invoke(TextKey.OperationStatus_StartMouseInterception);

			mouseInterceptor.Start();

			return OperationResult.Success;
		}

		public override OperationResult Revert()
		{
			// Non-kiosk fork: Removes the mouse hook.
			logger.Info("Deregistering mouse hook...");
			StatusChanged?.Invoke(TextKey.OperationStatus_StopMouseInterception);

			mouseInterceptor.Stop();

			return OperationResult.Success;
		}
	}
}
