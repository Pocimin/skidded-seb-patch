# Safe Exam Browser Patcher

A patch that converts Safe Exam Browser into a standard, non-restrictive desktop application.

> **Disclaimer:** This work is intended for research and educational purposes. It creates a
> non-restrictive educational fork of Safe Exam Browser and is not intended to bypass security
> measures in deployed exam environments.

- Currently supported SEB version: 3.10.2.920 (Latest!)
- Older SEB versions: the patch for SEB 3.10.1.864 is available on the [3.10.1 branch](https://github.com/Pocimin/skidded-seb-patch/tree/3.10.1).

## But Whats Different?

- updated the patch to 3.10.2.920, including neutralizing the brand-new native seb_x64.dll anti-tamper check that crashes patched binaries (the crash I fixed)
- Kiosk mode: no more explorer.exe termination, no private desktop switching, no work-area shrinking/wallpaper removal
- Stealth off: SetWindowDisplayAffinity capture exclusion disabled → SEB windows screenshot normally
- Policy aborts gone: remote session / VM detection only logged, never aborts; sticky keys & accessibility untouched, meaning full VM bypass!
- bek.txt override (Documents\rexnjordy\SEBPatch\bek.txt) to control the browser exam key (only us has this!)

## Downloading and installing
You can get the latest executable from [releases](https://github.com/Pocimin/skidded-seb-patch/releases/latest). If you need help about the installation, check the [wiki](https://git.rexnjordy.freeddns.org/school-cheating/SEBPatch/wiki).

## Credits
originally made by vichingo455, but it still had some restrictions so I removed the rest, and updated it to latest.
* [Vichingo455's Original Software Repository](https://software-repository-website.vercel.app/Random%20Files/Projects/SEBPatch/)

## Credits (Legal)
This project uses the same license as Safe Exam Browser, so it's completely legal.
However, it should be used with caution. I don't recommend cheating in exams as it could lead to educational consequences.
Safe Exam Browser is a product copyrighted by ETH Zurich and is modified here under the MPL License.

## Made with love nznt!
