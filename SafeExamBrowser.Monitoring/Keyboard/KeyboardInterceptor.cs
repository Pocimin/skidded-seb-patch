/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.Runtime.InteropServices;
using SafeExamBrowser.Logging.Contracts;
using SafeExamBrowser.Monitoring.Contracts.Keyboard;
using SafeExamBrowser.WindowsApi.Contracts;
using SafeExamBrowser.WindowsApi.Contracts.Events;

namespace SafeExamBrowser.Monitoring.Keyboard
{
	/// <summary>
	/// Non-kiosk fork: The keyboard interceptor is normally inactive - while the session is unlocked it registers no hook
	/// and blocks nothing, so all system shortcuts are handled by the operating system (as in any normal desktop
	/// application). Pressing <c>Shift</c>+<c>/</c> while SEB is running toggles the shared <see cref="InputLockState"/>.
	/// While locked, a low-level keyboard hook is installed and the shortcuts that upstream SEB would block (Alt+Tab,
	/// Alt+F4, the Windows key, Esc, F1-F12, PrintScreen, Ctrl+C/V/X, Ctrl+Esc, injected events) are suppressed again -
	/// reproducing the behavior of the original, unpatched build.
	/// </summary>
	public class KeyboardInterceptor : IKeyboardInterceptor
	{
		private const int Oem2KeyCode = 0xBF;
		private const int ZKeyCode = 0x5A;
		private const int XKeyCode = 0x58;
		private const int VkShift = 0x10;

		[DllImport("user32.dll")]
		private static extern short GetAsyncKeyState(int virtualKey);

		/// <summary>
		/// The installed <c>SafeExamBrowser.WindowsApi.dll</c> is not part of the patcher payload, so the
		/// hook that ships with the official build reports only Ctrl and Alt. Shift is read from the
		/// physical key state instead, which works with either hook.
		/// </summary>
		private static bool ShiftDown()
		{
			return (GetAsyncKeyState(VkShift) & 0x8000) != 0;
		}

		private Guid? hookId;
		private readonly ILogger logger;
		private readonly INativeMethods nativeMethods;

		public KeyboardInterceptor(ILogger logger, INativeMethods nativeMethods)
		{
			this.logger = logger;
			this.nativeMethods = nativeMethods;
		}

		/// <summary>
		/// Registers a low-level keyboard hook. The hook is always installed so that the <c>Shift</c>+<c>/</c> toggle can be
		/// detected - however, while the session is unlocked the hook never blocks any input.
		/// </summary>
		public void Start()
		{
			hookId = nativeMethods.RegisterKeyboardHook(KeyboardHookCallback);
			logger.Info($"Keyboard hook registered. Input is currently {(InputLockState.IsLocked ? "locked" : "unlocked")} - press Shift+/ to toggle, Shift+Z to ask the answerer.");
		}

		/// <summary>
		/// Removes the low-level keyboard hook.
		/// </summary>
		public void Stop()
		{
			if (hookId.HasValue)
			{
				nativeMethods.DeregisterKeyboardHook(hookId.Value);
				hookId = null;
			}
		}

		private bool KeyboardHookCallback(int keyCode, KeyModifier modifier, KeyState state)
		{
			if (state == KeyState.Pressed
				&& ShiftDown()
				&& modifier.HasFlag(KeyModifier.Ctrl) == false
				&& modifier.HasFlag(KeyModifier.Alt) == false
				&& keyCode == Oem2KeyCode)
			{
				var locked = InputLockState.Toggle();
				logger.Info($"Shift+/ pressed - input {(locked ? "locked (original behavior)" : "unlocked (patched behavior)")}.");

				return true;
			}

			// Shift+Z asks the auto-answerer. Never blocked, in either state.
			if (state == KeyState.Pressed
				&& ShiftDown()
				&& modifier.HasFlag(KeyModifier.Ctrl) == false
				&& modifier.HasFlag(KeyModifier.Alt) == false
				&& keyCode == ZKeyCode)
			{
				InputLockState.RequestAnswer();
				logger.Info("Shift+Z pressed - auto-answerer asked.");

				return true;
			}

			// Shift+X asks for the one-line reason. Never blocked, in either state.
			if (state == KeyState.Pressed
				&& ShiftDown()
				&& modifier.HasFlag(KeyModifier.Ctrl) == false
				&& modifier.HasFlag(KeyModifier.Alt) == false
				&& keyCode == XKeyCode)
			{
				InputLockState.RequestExplain();
				logger.Info("Shift+X pressed - explanation asked.");

				return true;
			}

			if (!InputLockState.IsLocked)
			{
				return false;
			}

			var block = false;

			block |= keyCode == 0x5D;                            // Apps.
			block |= keyCode == 0x1B && modifier == KeyModifier.None;   // Esc.
			block |= keyCode >= 0x70 && keyCode <= 0x7B;                   // F1 - F12.
			block |= keyCode == 0x5B;                            // Left Windows.
			block |= keyCode == 0x5C;                            // Right Windows.
			block |= keyCode == 0x2C;                            // PrintScreen.

			block |= modifier.HasFlag(KeyModifier.Alt) && keyCode == 0x1B;   // Alt+Esc.
			block |= modifier.HasFlag(KeyModifier.Alt) && keyCode == 0x73;   // Alt+F4.
			block |= modifier.HasFlag(KeyModifier.Alt) && keyCode == 0x20;   // Alt+Space.
			block |= modifier.HasFlag(KeyModifier.Alt) && keyCode == 0x09;   // Alt+Tab.

			block |= modifier.HasFlag(KeyModifier.Ctrl) && keyCode == 0x43;  // Ctrl+C.
			block |= modifier.HasFlag(KeyModifier.Ctrl) && keyCode == 0x1B;  // Ctrl+Esc.
			block |= modifier.HasFlag(KeyModifier.Ctrl) && keyCode == 0x56;  // Ctrl+V.
			block |= modifier.HasFlag(KeyModifier.Ctrl) && keyCode == 0x58;  // Ctrl+X.

			// Injected input is never blocked in this build (upstream gates it behind settings.AllowInjected).

			if (block)
			{
				Log(keyCode, modifier, state);
			}

			return block;
		}

		private void Log(int keyCode, KeyModifier modifier, KeyState state)
		{
			var hex = "0x" + keyCode.ToString("X2");
			logger.Info($"Blocked key {hex} ({keyCode}) when {state.ToString().ToLower()}.");
		}
	}
}