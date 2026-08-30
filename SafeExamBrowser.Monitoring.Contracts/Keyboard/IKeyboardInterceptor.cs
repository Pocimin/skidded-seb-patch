/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

namespace SafeExamBrowser.Monitoring.Contracts.Keyboard
{
	/// <summary>
	/// Non-kiosk fork: Historically intercepted all keyboard input (except the Secure Attention Sequence:
	/// https://en.wikipedia.org/wiki/Secure_attention_key). In this build, keyboard input is never intercepted
	/// or blocked - all system shortcuts are handled by the operating system.
	/// </summary>
	public interface IKeyboardInterceptor
	{
		/// <summary>
		/// Non-kiosk fork: No-op, no keyboard hook is installed.
		/// </summary>
		void Start();

		/// <summary>
		/// Non-kiosk fork: No-op, there is no keyboard hook to release.
		/// </summary>
		void Stop();
	}
}
