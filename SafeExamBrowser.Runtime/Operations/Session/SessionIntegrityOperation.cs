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
	/// Non-kiosk fork: The session integrity operation no longer modifies or enforces any operating system
	/// accessibility configuration. Sticky keys are never disabled, and the cursor and ease of access
	/// configurations are never verified. All accessibility features of the operating system remain fully
	/// available to the user.
	/// </summary>
	internal class SessionIntegrityOperation : SessionOperation
	{
		public override event StatusChangedEventHandler StatusChanged;

		public SessionIntegrityOperation(Dependencies dependencies) : base(dependencies)
		{
		}

		public override OperationResult Perform()
		{
			// Non-kiosk fork: Sticky keys, cursor configuration and ease of access are left untouched. The
			// original integrity verification (which could abort the session) has been removed.
			Logger.Info("Session integrity enforcement is disabled in this non-kiosk build. Accessibility configuration is left untouched.");
			StatusChanged?.Invoke(TextKey.OperationStatus_VerifySessionIntegrity);

			return OperationResult.Success;
		}

		public override OperationResult Repeat()
		{
			Logger.Info("Session integrity enforcement is disabled in this non-kiosk build. Skipping re-verification.");
			StatusChanged?.Invoke(TextKey.OperationStatus_VerifySessionIntegrity);

			return OperationResult.Success;
		}

		public override OperationResult Revert()
		{
			// Non-kiosk fork: Sticky keys were never disabled, nothing to restore.
			Logger.Info("Session integrity enforcement is disabled in this non-kiosk build. Nothing to revert.");

			return OperationResult.Success;
		}
	}
}
