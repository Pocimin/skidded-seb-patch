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
	/// Non-kiosk fork: Virtual machines are never blocked. The configured virtual machine policy is not enforced;
	/// the application runs like any normal desktop application, including inside virtual machines. The detection
	/// result is still logged for transparency.
	/// </summary>
	internal class VirtualMachineOperation : SessionOperation
	{
		private readonly IVirtualMachineDetector detector;

		public override event StatusChangedEventHandler StatusChanged;

		public VirtualMachineOperation(Dependencies dependencies, IVirtualMachineDetector detector) : base(dependencies)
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
			// Non-kiosk fork: The 'VirtualMachinePolicy.Deny' setting is intentionally not enforced. Running in a
			// virtual machine is allowed, as befits a normal desktop application (and is often required for
			// research and educational purposes).
			Logger.Info("Validating virtual machine policy...");
			StatusChanged?.Invoke(TextKey.OperationStatus_ValidateVirtualMachinePolicy);

			if (detector.IsVirtualMachine())
			{
				Logger.Info("Detected virtual machine. Virtual machines are allowed in this non-kiosk build, continuing...");
			}
			else
			{
				Logger.Info("No virtual machine detected, continuing...");
			}

			return OperationResult.Success;
		}
	}
}
