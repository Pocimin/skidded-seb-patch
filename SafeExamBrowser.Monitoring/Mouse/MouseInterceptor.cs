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

namespace SafeExamBrowser.Monitoring.Mouse
{
	/// <summary>
	/// Non-kiosk fork: The mouse interceptor no longer installs a low-level mouse hook (WH_MOUSE_LL) and therefore
	/// does not intercept, suppress or modify any mouse input. Right, middle and auxiliary mouse buttons behave
	/// exactly as the operating system and the hosted browser define it, like in any other desktop application.
	/// </summary>
	public class MouseInterceptor : IMouseInterceptor
	{
		private readonly ILogger logger;

		/// <summary>
		/// Note: The former <c>INativeMethods</c> and <c>MouseSettings</c> constructor parameters have been removed,
		/// as no mouse hook is registered anymore. The <c>MouseSettings</c> (AllowRightButton, AllowMiddleButton, ...)
		/// are retained in the configuration model for compatibility with existing configuration files, but they have
		/// no effect in this build.
		/// </summary>
		public MouseInterceptor(ILogger logger)
		{
			this.logger = logger;
		}

		/// <summary>
		/// No-op: No system-wide mouse hook is installed. Mouse input is never intercepted or blocked.
		/// </summary>
		public void Start()
		{
			logger.Info("Mouse interception is disabled in this non-kiosk build. No mouse hook will be registered.");
		}

		/// <summary>
		/// No-op: There is no mouse hook to release.
		/// </summary>
		public void Stop()
		{
			logger.Info("Mouse interception is disabled in this non-kiosk build. Nothing to stop.");
		}
	}
}
