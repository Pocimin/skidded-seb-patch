/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.Monitoring.Contracts.Mouse;
using SafeExamBrowser.WindowsApi.Contracts;
using SafeExamBrowser.WindowsApi.Contracts.Events;

namespace SafeExamBrowser.Monitoring.Mouse
{
	/// <summary>
	/// Non-kiosk fork: While the session is unlocked, no mouse input is intercepted or blocked - right, middle and
	/// auxiliary mouse buttons behave exactly as the operating system and the hosted browser define. The shared
	/// <see cref="InputLockState"/> is only honored while it is locked (toggled with <c>Ctrl</c>+<c>/</c>): the right,
	/// middle and auxiliary mouse buttons are then suppressed, reproducing the behavior of the original, unpatched build.
	/// </summary>
	public class MouseInterceptor : IMouseInterceptor
	{
		private Guid? hookId;
		private readonly ILogger logger;
		private readonly INativeMethods nativeMethods;

		public MouseInterceptor(ILogger logger, INativeMethods nativeMethods)
		{
			this.logger = logger;
			this.nativeMethods = nativeMethods;
		}

		/// <summary>
		/// Registers a low-level mouse hook so input can be blocked the moment the session is locked. While unlocked, the
		/// hook never blocks any input.
		/// </summary>
		public void Start()
		{
			hookId = nativeMethods.RegisterMouseHook(MouseHookCallback);
			logger.Info("Mouse hook registered - input is only blocked while locked (Ctrl+/ to toggle).");
		}

		/// <summary>
		/// Removes the low-level mouse hook.
		/// </summary>
		public void Stop()
		{
			if (hookId.HasValue)
			{
				nativeMethods.DeregisterMouseHook(hookId.Value);
				hookId = null;
			}
		}

		private bool MouseHookCallback(MouseButton button, MouseButtonState state, MouseInformation info)
		{
			if (!InputLockState.IsLocked)
			{
				return false;
			}

			var block = false;

			block |= button == MouseButton.Auxiliary;
			block |= button == MouseButton.Middle;
			block |= button == MouseButton.Right;

			if (block)
			{
				logger.Info($"Blocked {button.ToString().ToLower()} mouse button when {state.ToString().ToLower()}.");
			}

			return block;
		}
	}
}