# Soda Terminal upstream fork

- Upstream: `ZztIsolation/ZZZ-Scanner.Next`
- Tag: `scanner-1.0.49`
- Commit: `ff90891140016d3f1b738d73cb6cd9b291e17cec`
- License: MIT; see `LICENSE`.

## Screen Scan 1.5.3

Runtime RC8.51 pairs scanner r61 with Helper 2.5.6. The scanner checks window identity, header placement, scrollbar position and English stat labels. Esc stops an active scan while the game is in the foreground. The Helper allows time to collect results and review images before it exits. Setup recognizes 1.5.1 and 1.5.2 for recovery and supports keyboard scrolling in long installation details.

`Launcher/Resources/scanFeedback.contract.json` contains the contract embedded in the Helper. `Launcher/scanFeedback.contract.json` mirrors it. The two files use LF line endings to preserve the embedded bytes on Windows. The Helper links its lifecycle implementation from `shared/LoopbackLifetime.cs`. The installer uses `shared/InstallerControls.cs`.

## Screen Scan 1.5.1

Scanner r59 compares the starting row and adjacent frames through hover release. Runtime RC8.48 keeps the existing Helper 2.5.5 and PP-OCRv6 files. The installer recognizes 1.5.0 for upgrade and recovery. Live game verification remains pending.

## Screen Scan 1.5.0

Helper 2.5.5 tracks verified row advances separately from checked targets. Scanner r58 records the warehouse count and whether all S-Rank Discs come first after a verified full traversal. Marking still requires individual identity checks. RC8.47 updates the OCR dependency YamlDotNet to 18.1.2. The installer recognizes 1.4.8 and the 1.4.9 test build during recovery.

## Screen Scan 1.4.8

Helper 2.5.4 and r57 use marking protocol v4. The scanner waits for consecutive stable detail frames and checks the requested identity at the selected index before applying a mark. A position mismatch stops the operation. Local clients can traverse verified empty gaps in batches. Cloud sessions and dense scrollbars use single-row verification. This does not unlock, clear marks or dismantle items.

Based in part on [IButterfieldI's contribution](https://github.com/Fizz-McBubble/soda-terminal-scanner/pull/2), with separate position checks and cloud behavior. See the MIT license.

## Screen Scan 1.4.7

Includes the 1.4.6 bounded return-to-top changes. Scanning and marking now confirm the inventory is at the top before targeting a row and wait for transient selection or scrollbar drift to settle. An ambiguous position still stops the operation. No new game permissions are required.

## Soda runtime integration

| Component | Runtime implementation | Responsibility |
| --- | --- | --- |
| Capture session | `Scanning/ScanController.cs`, `Scanning/CaptureSources.cs` | The fork owns production capture and session orchestration. |
| Game window and navigation | `Scanning/GameWindow.cs`, `Scanning/ScanController.cs`, `Interop/NativeMethods.cs` | The fork verifies the foreground game window before navigation and capture. |
| PP-OCRv6 | `Ocr/PpOcrV6ProcessRecognizer.cs`, `Soda.ScannerPpOcrV6` | The fork orchestrates the independent OCR component; there is no automatic PP-OCRv5 fallback. |
| Helper and browser handoff | `Launcher/DirectForkHttpHelperServer.cs` | The loopback Helper starts the fork directly; browser review and import retain the R4 integrity and account-write boundaries. |

See the patch ledger below for implementation differences from the pinned upstream version.

## Helper upgrade safety

- Validate that an upgrade targets the same installation root; do not automatically take over a Helper from another data root.
- Save and verify the existing executable before stopping or replacing it.
- Restore the verified backup when replacement or synchronous startup fails. Keep `*.previous-install` available for recovery.
- Installer and runtime releases have separate versioned assets. Use the repository Release pages for current downloads and retain older pinned assets needed for recovery.

## Patch ledger

1. `SCANNER-UPSTREAM-R10B`: treat a strongly blank value ROI in the final substat pair as the terminal boundary when the adjacent name ROI is a visual false positive. This is restricted to the final pair and requires an exact blank value probe; ambiguous or non-terminal incomplete pairs remain fail-closed. Target selection, panel change, complete accepted ROI pairs, stable-frame, duplicate, and partial-result gates are unchanged.
2. `SCANNER-UPSTREAM-R10C`: make Soda's native PP-OCRv6 worker the default OCR engine and keep upstream PP-OCRv5 only as an explicit oracle option. The adapter projects the frozen seven-field contract onto the upstream 450x517 full detail panel, preserves unparseable results as `needs_review`, and writes an R4 staging manifest with dynamic totals and reproducible hashes. Capture/navigation gates from R10B are unchanged.
3. `SCANNER-UPSTREAM-R10D`: normalize PP-OCRv6 stat fields through the drive-disc slot, rarity, level, legal-value ranges, and catalog aliases before the upstream cleaner accepts them. Only a unique domain candidate is accepted; ambiguous values and incomplete substat sets remain named review results. The R10B export is used only by the test replay oracle and is not a production dependency. Model weights, capture/navigation behavior, R4 schema, and the explicit PP-OCRv5 oracle boundary are unchanged.
4. `SCANNER-UPSTREAM-R10E-P1`: make R4 item state depend on complete, uniquely parsed domain fields and known lock state rather than a raw OCR-score diagnostic alone. Low scores remain in field confidence/evidence and telemetry, while parser/field gaps, duplicate or invalid structure, and `lock_unknown` remain fail-closed review blockers. The TypeScript R4 schema, hash resolver, and import semantics are unchanged.
5. `SCANNER-UPSTREAM-R10F`: expose zero-input runtime probes and package the complete self-contained fork as the sole production capture/OCR/R4 executable. The Helper uses the fork session protocol directly and has no automatic legacy capture or PP-OCRv5 fallback. For a Helper-launched elevated child, foreground activation now attaches to the current foreground input thread and verifies that the game handle actually became foreground before any capture or input; failure remains fail-closed as `game_foreground_handoff_failed`. Navigation, panel, OCR-domain, lock, R4 schema, and import semantics are unchanged.
6. `SCANNER-R4-INTEGRITY-R12A`: emit R4 manifest v2 and bind the payload hash to every persisted review-semantic item field: identity, duplicate/lock state, candidate, field evidence, confirmations, issues, state, and capture evidence. `updatedAt` and account-scope storage wrappers are explicitly excluded as bookkeeping. Canonical JSON recursively sorts object keys, preserves array order and nulls, and hashes the UTF-8 bytes with SHA-256; source identity semantics are unchanged.
7. `SCANNER-REVIEW-R11B-P0B`: map only the observed aliases `撩牙重金属` and `療牙重金属` to the existing canonical `獠牙重金属` catalog entry, and project Cleaner diagnostics into one protected R4 v2 root issue plus cascading missing fields. Slot-IV, slot-VI, elemental main-stat, incomplete-substat, and unknown-lock reviews remain fail-closed; capture/navigation, OCR preprocessing, catalog status, and import semantics are unchanged.
8. `SCANNER-REVIEW-R11B-P0C`: preserve the Cleaner export accumulated before a structured parser failure, continue parsing independent substat rows after a main-stat ambiguity, and attach versioned legal-domain options or an explicit `unresolved-only` marker to existing R4 v2 field evidence. Percent/flat stat identity and substat upgrade counts are derived from the same Cleaner value-domain rules, so the existing TypeScript review transaction can reassess user selections without changing the R4 schema. Unresolved fields remain `needs_review`; no default or oracle value is introduced.
9. `SCANNER-USER-JOURNEY-R13D`: publish the player Helper as a background `WinExe`, keep an explicit `--console` diagnostic mode, and let the ordinary-integrity Helper restart only the scanner child through the existing Windows `runas` path when the scanner reports `elevation_required`. A no-output access probe runs before a scan directory is created, so the permission handoff does not create an empty session. Helper and browser both reject duplicate start requests and expose checking, UAC, failure, and retry states; scan, R4, and account-write semantics are unchanged.
10. `SCANNER-OCR-CLOSURE-R18`: consume the frozen `450x517` field geometry directly for every PP-OCRv6 item and materialize each canonical field crop before recognition. This removes the former hand-projected, overlapping row bands and prevents non-zero source offsets from selecting a neighboring heading or row. The same Cleaner and unique-domain acceptance rules remain authoritative; no model, fallback, R4, lock, navigation, or import contract changes.
11. `SCANNER-NAV-OCR-R22`: carry the already-selected native edge target forward as the next visual row 3 / column 1 capture, so a verified one-row advance no longer clicks the previous row's last cell before continuing. The carry is accepted only with changed-list identity, stable selection presence, and stable readable ROIs; insufficient evidence remains fail-closed. PP-OCRv6 parse failures with an empty or low-confidence field receive one same-geometry luminance-normalized pass. Raw and normalized field groups may complement one another, but a result is accepted only when every domain-valid combination converges on one canonical disc; zero or multiple candidates remain `needs_review`. No PP-OCRv5 fallback, guessed value, relaxed domain, account write, or import behavior is introduced.
12. `SCANNER-HELPER-INTEGRITY-R23`: normalize JSON numbers and emit unescaped UTF-8 text when the loopback Helper replaces local evidence paths with opaque browser handles and refreshes the R4 v2 payload hash. This makes the Helper's canonical bytes identical to the browser's `JSON.parse`/`JSON.stringify` contract while preserving the full semantic payload and fail-closed SHA-256 gate. No scan result, evidence image, account data, or formal import is modified.
