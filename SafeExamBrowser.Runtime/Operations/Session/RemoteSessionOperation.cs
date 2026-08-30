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
using SafeExamBrowser.Monitoring.Contracts;

namespace SafeExamBrowser.Runtime.Operations.Session
{
	/// <summary>
	/// Non-kiosk fork: Remote sessions are never blocked. The configured remote session policy is not enforced;
	/// the application runs like any normal desktop application, including inside remote desktop sessions. The
	/// detection result is still logged for transparency.
	/// </summary>
	internal class RemoteSessionOperation : SessionOperation
	{
		private readonly IRemoteSessionDetector detector;

		public override event StatusChangedEventHandler StatusChanged;

		public RemoteSessionOperation(Dependencies dependencies, IRemoteSessionDetector detector) : base(dependencies)
		{
			this.detector = detector;
		}

		public override OperationResult Perform()
		{
			return ValidatePolicy();
		}

		public override OperationResult Repeat()
		{
			return ValidatePolicy();
		}

		public override OperationResult Revert()
		{
			return OperationResult.Success;
		}

		private OperationResult ValidatePolicy()
		{
			// Non-kiosk fork: The 'DisableRemoteConnections' policy is intentionally not enforced. Running in a
			// remote session is allowed, as befits a normal desktop application.
			Logger.Info("Validating remote session policy...");
			StatusChanged?.Invoke(TextKey.OperationStatus_ValidateRemoteSessionPolicy);

			if (detector.IsRemoteSession())
			{
				Logger.Info("Detected remote session. Remote sessions are allowed in this non-kiosk build, continuing...");
			}
			else
			{
				Logger.Info("No remote session detected, continuing...");
			}

			return OperationResult.Success;
		}
	}
}
