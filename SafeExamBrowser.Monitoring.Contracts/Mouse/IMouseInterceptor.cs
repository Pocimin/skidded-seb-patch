/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

namespace SafeExamBrowser.Monitoring.Contracts.Mouse
{
	/// <summary>
	/// Non-kiosk fork: Historically intercepted all mouse input. In this build, mouse input is never intercepted
	/// or blocked - all mouse buttons behave as defined by the operating system and the hosted browser.
	/// </summary>
	public interface IMouseInterceptor
	{
		/// <summary>
		/// Non-kiosk fork: No-op, no mouse hook is installed.
		/// </summary>
		void Start();

		/// <summary>
		/// Non-kiosk fork: No-op, there is no mouse hook to release.
		/// </summary>
		void Stop();
	}
}
