/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.Monitoring.Contracts.Keyboard;

namespace SafeExamBrowser.Monitoring.Keyboard
{
	/// <summary>
	/// Non-kiosk fork: The keyboard interceptor no longer installs a low-level keyboard hook (WH_KEYBOARD_LL) and
	/// therefore does not intercept, suppress or modify any keyboard input. All key combinations - including system
	/// shortcuts such as Alt+F4, Alt+Tab, the Windows key, Esc, the function keys and Ctrl+C/V/X - are handled
	/// exclusively by the operating system, exactly as in any other desktop application.
	/// </summary>
	public class KeyboardInterceptor : IKeyboardInterceptor
	{
		private readonly ILogger logger;

		/// <summary>
		/// Note: The former <c>INativeMethods</c> and <c>KeyboardSettings</c> constructor parameters have been removed,
		/// as no keyboard hook is registered anymore. The <c>KeyboardSettings</c> (AllowEsc, AllowAltF4, AllowSystemKey,
		/// ...) are retained in the configuration model for compatibility with existing configuration files, but they
		/// have no effect in this build.
		/// </summary>
		public KeyboardInterceptor(ILogger logger)
		{
			this.logger = logger;
		}

		/// <summary>
		/// No-op: No system-wide keyboard hook is installed. Keyboard input is never intercepted or blocked.
		/// </summary>
		public void Start()
		{
			logger.Info("Keyboard interception is disabled in this non-kiosk build. No keyboard hook will be registered.");
		}

		/// <summary>
		/// No-op: There is no keyboard hook to release.
		/// </summary>
		public void Stop()
		{
			logger.Info("Keyboard interception is disabled in this non-kiosk build. Nothing to stop.");
		}
	}
}
