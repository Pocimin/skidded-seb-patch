/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;

namespace SafeExamBrowser.Monitoring
{
	/// <summary>
	/// Non-kiosk fork: Holds the shared lock state for the runtime <c>Shift</c>+<c>/</c> toggle. When the user presses
	/// <c>Shift</c>+<c>/</c>, the keyboard interceptor flips <see cref="IsLocked"/>. While the session is <b>unlocked</b>
	/// (the default, matching the non-kiosk build) no input is blocked. While it is <b>locked</b>, input interception
	/// behaves like the upstream (original) SEB build: Alt+Tab, Alt+F4, the Windows key, Esc, F1-F12, PrintScreen,
	/// Ctrl+C/V/X, Ctrl+Esc and the right/middle/auxiliary mouse buttons are suppressed, the navigation (back/forward)
	/// toolbar buttons are hidden, and the window cannot be minimized, restored down or closed.
	/// </summary>
	/// <remarks>
	/// Lives in <c>SafeExamBrowser.Monitoring.dll</c> on purpose: that assembly is part of the patcher payload (it is
	/// replaced/installed alongside the patched binaries), so the type is always present in the patched installation.
	/// </remarks>
	public static class InputLockState
	{
		private static readonly object sync = new object();

		static InputLockState()
		{
			// A previous session may have died while the gestures were disabled; put them back before anything else.
			TouchpadGuard.RestoreIfStale();
		}

		/// <summary>
		/// Raised whenever <see cref="IsLocked"/> changes (after the toggle). Subscribers must marshal to their own
		/// thread (e.g. the UI dispatcher) before touching UI state, as the toggle originates from the keyboard hook thread.
		/// </summary>
		public static event Action<bool> LockStateChanged;

		/// <summary>
		/// Raised when the user presses <c>Shift</c>+<c>Z</c>. Subscribers capture the screen and ask the model; the
		/// handler runs on the keyboard hook thread, so it must hand the work off before doing anything slow.
		/// </summary>
		public static event Action AnswerRequested;

		/// <summary>
		/// Raised when the user presses <c>Shift</c>+<c>X</c>: a very short reason for the answer, nothing else.
		/// </summary>
		public static event Action ExplainRequested;

		/// <summary>
		/// Fired by the keyboard interceptor on <c>Shift</c>+<c>Z</c>.
		/// </summary>
		public static void RequestAnswer()
		{
			AnswerRequested?.Invoke();
		}

		/// <summary>
		/// Fired by the keyboard interceptor on <c>Shift</c>+<c>X</c>.
		/// </summary>
		public static void RequestExplain()
		{
			ExplainRequested?.Invoke();
		}

		/// <summary>
		/// <c>true</c> while the session is in "original"/locked mode, <c>false</c> while it is in "patched"/unlocked mode.
		/// </summary>
		public static bool IsLocked { get; private set; }

		public static bool Toggle()
		{
			lock (sync)
			{
				IsLocked = !IsLocked;

				// Touchpad gestures are driver/shell level and cannot be hooked; they are toggled through the per-user
				// precision touchpad configuration instead, with the previous state restored on unlock.
				if (IsLocked)
				{
					TouchpadGuard.Block();
				}
				else
				{
					TouchpadGuard.Restore();
				}

				LockStateChanged?.Invoke(IsLocked);
				return IsLocked;
			}
		}
	}
}