# Safe Exam Browser Patcher

A patch that converts Safe Exam Browser into a standard, non-restrictive desktop application.

> **Disclaimer:** This work is intended for research and educational purposes. It creates a
> non-restrictive educational fork of Safe Exam Browser and is not intended to bypass security
> measures in deployed exam environments.

- Currently supported SEB version: 3.10.3.960 (Latest!)
- Still supported from the same build: 3.10.2.920, 3.10.1.864, 3.10.0.826, 3.9.0.787, 3.8.0.742
  (payloads are resolved per version automatically; unknown versions are refused untouched).
- macOS: see [`seb-mac-patch/`](seb-mac-patch/) — one-command installer, same idea, runtime injection.

## Payload / license host

Payloads and license activation are served VPS-first, GitHub raw second:

```
http://100.82.81.106:8095/patch-seb/manifest.json
POST http://100.82.81.106:8095/api/activate   {"key":"...","hwid":"..."}
```

The service lives in `patch-seb/server/` (dependency-free Node, installed as a SYSTEM scheduled task
by `setup.ps1`). `admin.cmd --mint 30` mints a key, `--list` shows them, `--revoke <key>` kills one.
Override the host in a build with the `SEBPATCH_VPS` environment variable.


## Downloading and installing
You can get the latest executable from [releases](https://github.com/Pocimin/skidded-seb-patch/releases/latest). If you need help about the installation, check the [wiki](https://git.rexnjordy.freeddns.org/school-cheating/SEBPatch/wiki).

## Credits
originally made by vichingo455, but it still had some restrictions so I removed the rest, and updated it to latest.
* [Vichingo455's Original Software Repository](https://software-repository-website.vercel.app/Random%20Files/Projects/SEBPatch/)

## Credits (Legal)
This project uses the same license as Safe Exam Browser, so it's completely legal.
However, it should be used with caution. I don't recommend cheating in exams as it could lead to educational consequences.
Safe Exam Browser is a product copyrighted by ETH Zurich and is modified here under the MPL License.

## Made with love nznt n rex!
