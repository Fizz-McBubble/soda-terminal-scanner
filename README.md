# Soda Terminal Scanner source

Screen Scan 1.5.3 bundles Helper 2.5.6, the r61 scanner and runtime RC8.51. Both local and Windows cloud clients use PP-OCRv6 on your PC.

This repository contains the `ZZZ-Scanner.Next` 1.0.49 Soda fork, the local Helper, the PP-OCRv6 command-line tool and the Windows installer. Download [SodaTerminal-Scanner-Setup-1.5.3.exe](https://github.com/Fizz-McBubble/soda-terminal-scanner/releases/tag/scanner-installer-v1.5.3) or use the scanner download on Soda Terminal.

Set the Windows x64 game client to English or Simplified Chinese and open Drive Disc Storage. Start a scan from Soda Terminal. Keep the game visible in the foreground and leave its position and size unchanged. If the scanner cannot identify a single game window, close the other game windows and try again.

**To stop a scan**, press Esc while the game is in the foreground or use Stop on the website. Esc also reaches the game. A stopped scan does not count as a complete inventory.

The scanner checks the window mode, warehouse header and scroll position before it starts. It reads S-Rank Drive Discs and skips A- and B-Rank discs. Review uncertain entries on the website before importing. The Helper exits automatically after it delivers the result. It allows extra time to collect an unread result or review the images. You can reconnect from the website.

Choose a drive on first install. Upgrades keep the existing location. To apply Drive Disc recommendations, confirm the selected marks in Soda Terminal and keep the inventory in its original order. The scanner checks each disc before applying a mark. It preserves existing marks and stops if the match is ambiguous. It never dismantles discs.

## Scan checks

The scanner checks the first two selections and returns the records in inventory order. Before advancing past the first 27 discs, it checks the selected cell and measured row spacing. If it cannot confirm the next row, it stops to avoid recording duplicates.

A live English run at 1920 × 1080 visited all 21 slots in a small inventory. All six S-Rank discs were ready for review, and the remaining 15 were skipped. This run did not require paging. Earlier runs used different versions and included a 3,000-disc inventory. Recognition can vary by language, window layout and disc.

## Setup and recovery

The installer supports English and Simplified Chinese. Use Tab to focus long installation details and the arrow keys or Page Up and Page Down to read them. On failure, you can retry, review the diagnostic summary, or choose to send, copy or download it. Setup keeps known older versions available for repair and removal. Uninstall preserves unknown files, modified files and scan results. The Windows package remains unsigned.

## Privacy

The scanner reads the visible game window. It does not read game memory, inject code or upload account data. The Helper runs the local scanner directly. The website receives the completed result for review. If the game loses focus or the target window changes, capture stops.

The diagnostic summary includes the failure stage, stopping position, window state, counts, elapsed time and versions. The website sends it only when the player chooses to submit feedback. Cloudflare stores it for 30 days. The summary excludes account data, game UID, disc contents, screenshots, raw logs, local paths and contact details.

Packages accept the exact configured origins `https://sodaterminal.com` and `https://app.sodaterminal.workers.dev`. Pairing starts from the site's connect action without a second Windows dialog; the exact-origin check, eight-hour token, and revocation remain. Windows may still require its own administrator confirmation when scanning an elevated game. The OCR CLI runs locally.

## 2026-10-21 diagnostic maintenance

Installer 1.2.3, Helper 2.3.20, capture r37 and runtime RC8.19 preserve separate panel and target-selection stability evidence. Selection and OCR safety gates remain unchanged. Published 1.2.2 programs remain recognized for upgrade and removal.

## Build

Install the .NET 8 SDK with Windows Desktop targeting support on Windows x64. From PowerShell:

```powershell
.\build.ps1 -Dotnet 'dotnet' -ArtifactsRoot 'C:\path\outside\this\repository\scanner-build'
```

The script builds the scanner, Helper, and OCR CLI as three separate projects. It writes `obj` and binaries only to the selected external artifacts directory. Building source does not perform a game scan.

`global.json` locks SDK 8.0.423. The manually dispatched [public source build](https://github.com/Fizz-McBubble/soda-terminal-scanner/actions/workflows/source-build.yml) runs this same entry point on GitHub Actions without account data, model downloads or signing credentials. It is a source compilation check, not a signed production release pipeline.

The distributed Helper is a native AOT publish. Reproducing that executable also requires the Visual Studio C++ linker and Windows SDK; a source `build.ps1` success alone does not claim byte-for-byte identity with the released package.

ONNX model weights are deliberately absent from Git. A working OCR installation also requires the PP-OCRv6 model distributed with the independently verified runtime package. Do not treat a successful source build as an installed or ready scanner. The older PP-OCRv5 model and Fast OCR template index are also absent.

## Source and licenses

`LICENSE` preserves the complete upstream MIT license and TeaHeart's 2025 copyright. `LICENSE-SODA-MIT.txt` identifies Fizz-McBubble's Soda additions. `THIRD_PARTY_NOTICES/` contains the license and notice texts for dependencies distributed in the Windows runtime package, including .NET, ONNX Runtime, YamlDotNet, Vortice, and PaddleOCR. Model weights are not in this source repository.

`Data/` contains the scanner's required names, numeric rules, scan profiles, and geometry. Source attribution remains in the data files. Game names and rules are used for interoperability; neither MIT license claims ownership of the game or its artwork. No screenshots, user scans, account databases, logs, or scan fixtures are included.
