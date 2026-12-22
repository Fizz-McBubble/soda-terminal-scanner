# Marking safety and navigation performance

This change hardens the Screen Scan marking path and reduces the time spent
navigating past rows that are not targets. It does not change the mark buttons,
the OCR models, or the website's recommendation logic.

## Validated input-order finding

Marking consumes positions from Soda's `DiscMarkPlan`. A field investigation on
2026-12-23 found that an order produced through **Asset Quick Read** did not
match the discs at those physical positions in the game, while the user
independently validated that an order produced through **Screen Scan** matched
the displayed order and positions.

A diagnostic build logged the OCR identity read at each planned position and
mapped it back to the plan. At two checkpoints the plan expected the discs at
order indexes 1156 and 1166, but the live warehouse contained discs mapped to
original indexes 1334 and 1148. The same cell was therefore not a safe address
for the planned disc. Asset Quick Read implementation is outside this scanner
repository; this PR records the validated distinction and makes the consumer
fail closed rather than attempting to guess a replacement address.

## Safety changes

### Bind a mark to the exact planned identity

`ResolveSelectedMark` previously checked only whether the live identity was a
member of the desired lock/discard set. A different desired disc at the wrong
position could therefore be marked. It now requires the live identity to equal
`plan.Order[expectedIndex]` and to belong to the requested operation. A stale
or reordered plan raises `mark_position_uncertain` before any toggle click.
Diagnostic logs include the physical row/index, actual identity, and its
original plan indexes to make future provenance problems actionable.

This deliberately does not relocate targets from a stale plan. Use Screen Scan
to regenerate the order after the web-side import issue is fixed or before
restarting marking. The scanner cannot undo marks that were already written.

### Capture the mark baseline from a settled panel

`DiscMarkProbe.Read` can report readable buttons while the detail artwork is
still fading in. `WaitForMarkPanelStableAsync` now waits for consecutive stable
detail-probe signatures (bounded at 1200 ms local, 1800 ms cloud) before OCR
captures the identity baseline that later authorizes the click. Existing
post-click readback remains unchanged.

### Allow a bounded settle for unanchored local row release

A local release proof without an existing selection anchor previously stopped
after six short samples. Hover/scroll easing could outlast that window and
report `grid_moving` even though the list was about to settle. The unanchored
local budget is now 24 samples with gentle backoff. It still requires at least
two consecutive agreeing observations; alternating `OneRow` / `TwoRows`
decisions are never accepted. Anchored-local and cloud budgets are unchanged.

## Navigation performance

### Advance empty row gaps in verified batches

Before clicking a target, rows strictly between the current position and the
target are now moved in batches of at most eight wheel notches. This applies
only when at least two intermediate rows exist; the final approach still uses
the existing strict one-row path.

Each batch:

- spaces wheel detents by 100 ms so the game does not drop notches;
- compares before/after scrollbar thumb geometry and adaptive row pitch;
- accepts only clear, same-direction movement to a whole row count within the
  requested batch (at most 0.35 row residual);
- requires three stable viewport/thumb observations after releasing the list;
- rejects ambiguous travel or timeouts without clicking; the run stops with
  `grid_moving`, `row_uncertain`, or `position_unclear` rather than guessing a
  target.

### Faster upward reset with unchanged confirmation

Upward scrolling is idempotent at the first row, so reset uses larger paced
pulses and a higher hard safety bound:

| Setting | Before | After |
|---|---:|---:|
| Wheel events per upward pulse | 12 | 48 |
| Recovery notch interval | profile value (20 ms here) | 15 ms |
| Settle after pulse | 160 ms | 120 ms |
| Color probe sample spacing | 40 ms | 32 ms |
| Maximum upward ticks | min(profile, 1024) | 2048 |

The existing top-color/geometry probes and two stable matches remain required.
The larger ceiling prevents a large local library from stopping short of the
top merely because a legacy profile ceiling was lower.

## Verification

The new `Tests/MarkFadeRegression` executable covers 11 deterministic cases:
detail-fade ordering and abort, unchanged final readback, hook lifetime,
unanchored and anchored/cloud release budgets, bulk displacement acceptance
and rejection, upward reset at ordinary and deep libraries, and strict
position-bound identity. Existing marking and screenshot code is unchanged
outside these gates.

```powershell
dotnet run --project Tests\MarkFadeRegression\MarkFadeRegression.csproj -c Release -p:NuGetAudit=false
dotnet build ZZZ-Scanner.Next.csproj -c Release -p:NuGetAudit=false
```

Observed on a local 2560x1440 Windows game window (GDI):

- all 11 tests passed;
- legacy single-row movement was about 2.7 rows/s; 13 full eight-row batches
  advanced 104 rows in about 16.3 s, or about 6.4 rows/s (>2.3x);
- upward reset delivery improved from 22.4 ticks/s to 47.3 ticks/s (~2.11x),
  with one run returning from the back of a 1420-item library in 9.126 s;
- controlled single-target locks were written and verified in the game;
- replaying a known stale plan with the identity guard installed stopped at the
  first mismatched position with `locked=0, discarded=0`.

Performance figures are environment-specific measurements, not guarantees.
The new safety guard intentionally rejects positional plans whose provenance
does not match the live warehouse, even if the wrong-position disc is also on
the desired list.
