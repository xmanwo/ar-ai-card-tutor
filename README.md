# AR AI Card Tutor

Mixed-reality coaching app for the **real** card game **UNO**, built for **Meta Quest 3** with Unity.

Players play with **physical cards**. Using the headset camera (passthrough), the app reads
the cards in the player's hand and the card played to the table, then a **rules engine**
decides whether a move is legal and an **on-screen AI text layer** explains the rules and
coaches the player.

## Unity version

**Use Unity 6.3 LTS — i.e. any `6000.3.x` patch.**

- Preferred exact version: **`6000.3.25f1`**.
- If your machine cannot install that patch, **any other `6000.3.x` LTS patch is fine**.
  Open the project, let Unity update `ProjectVersion.txt`, and commit that change on its own.
- Do **not** use Unity 6.2, 6.4 or 6.5.

Modules needed: **Android Build Support**, **OpenJDK**, **Android SDK & NDK Tools**.
Target platform: **Meta Quest 3** (Meta Quest build profile, OpenXR + Meta XR SDK).

## Open the project

1. Clone this repository (GitHub Desktop: File → Clone repository).
2. Unity Hub → Add → Add project from disk → select `unity/AICardTutor`.
3. The first open takes a few minutes while Unity builds its Library folder.

## Repository layout

| Folder | Contents |
| --- | --- |
| `unity/AICardTutor/` | The Unity project – open this folder in Unity Hub |
| `docs/` | Setup guide, meeting notes, sketches, user-study plan |
| `data/` | Not in Git – only a README with the shared-drive link |

## Team and ownership

| Person | Role | Owns |
| --- | --- | --- |
| `<github-username>` | <role> | e.g. `Scripts/Rules`, `Main.unity` |
| `<github-username>` | <role> | e.g. `Scripts/AI` |
| `<github-username>` | <role> | e.g. `Scripts/Cards` |
| `<github-username>` | <role> | e.g. `Scripts/UI` |

## Rules

1. Same Unity version for everyone.
2. Never commit `Library/`.
3. Always commit `.meta` files together with their assets.
4. One person edits a scene at a time; `SampleScene.unity` has one owner.
5. Work on a branch (`name/topic`, where `name` is your GitHub username), and merge into `main` through a pull request
   (**at least 1 approval required**). Do not push directly to `main`.
6. No Git LFS: photos, videos and `.apk` builds go on the shared drive, never in Git.

Full setup guide: [`docs/Setup_Guide.md`](docs/Setup_Guide.md).

## Current Quest implementation

The working scene is `unity/AICardTutor/Assets/Scenes/SampleScene.unity`.
Build and run the Android app on Quest 3. Scan and confirm the starting discard and hand
separately. A Wild discard also needs its active colour selected.

- Card faces replace the long hand text list, including repeated cards and pagination.
- The left preview shows the original photo and the actual cropped recognition input
  from the same capture. Green marks an uploaded crop; amber marks full-frame fallback.
- Auto focus uses tracked palms to choose a nearby card-corner cluster. The cluster
  determines crop size; head/hand tracking follows its movement. Left, Right and Off
  remain optional overrides. Missing tracking, empty crops and tracking jumps recover
  through full-frame recognition.
- The default Scan Hand / Confirm path uses the five-second timer and freeze control.
- Select **Start Live** to reuse Scan Hand continuously. Each face needs at least five
  agreeing recognition replies; the winning label uses its best-confidence observation.
  Live retains its own verified hand and discard, separately from manual Scan/Confirm.
  Starting Live reads a snapshot of the manually confirmed top card; Live plays/draws
  never overwrite the manual hand, review draft, photo or saved discard. Stop Live
  restores the manual view, and resuming Live retains its separate inventory.
- Five agreeing replies establish a Live face; a new draw also needs three matching
  completed scans plus duplicate-corner geometry checks. Already verified
  cards do not have to repeat enrollment every round. Completed scans compare presence
  against the retained inventory. Unrelated extra tracks cannot restart the round's
  stability timer or inflate its retained-card count.
- Two or more missing retained cards or an unstable round leave the Live hand unchanged.
  One legal card missing in two consecutive completed scans moves from the Live hand to
  its discard, even if unrelated extra detections appear. Those extra detections do not
  simultaneously become draws. A recovered card, network error or broad occlusion resets
  this missing-card streak. This policy relies on repeated absence and rules without a
  movement path or a blue play zone.
- A single verified addition counts as a normal draw only when all old retained cards remain
  present and the old hand has no legal play against the confirmed top card. New draws receive a blue border; playable
  Live cards receive a thick green border. A newly drawn playable card shows a blue outer
  edge and a green inner edge. The latest draw marker remains until the next accepted
  draw/play; switching modes does not clear the separate Live record.
- Live recognizes hand cards only inside the green crop and checks the same frame outside
  it for the discard. A purple box marks that table candidate; five agreeing camera replies
  update the top. Ambiguous outside cards keep the previous confirmed top. Same-kind +2/+4
  stacking uses the RuleSet switches; draw counts are conditional advice, never inferred turns.
  Same-face stacks require explicit confirmation; repeated static frames do not add penalties.
  See [Live delivery notes](docs/live_delivery_20261203.md) for the offline dependency package
  and the current incomplete validation status.
- A played Wild moves to the Live discard, then waits for its active colour. **Scan
  Discard** exits Live and uses the existing scan/colour/Confirm controls. Reopening
  Live reads that newly confirmed table snapshot while retaining its own hand.
- **Tools → AR AI Card Tutor → Check Live hand stability and isolation** runs offline
  Unity checks of voting, retained cards, occlusions, duplicate faces, legal/illegal
  disappearances, draws, actual card borders and mode switching without camera/server/API
  requests. These checks do not replace a Build And Run and Quest test.
- Recognition rectangles use the same normalized 2D image bounds as the original photo
  overlay, rendered through a transparent camera canvas for XR. There are no spatial
  card objects, wrist-rotation anchors or LineRenderers. Both the green crop and all
  raw corner boxes commit together when the matching scan reply arrives.
- The image-to-eye mapping uses the RGB lens rotation, translation and intrinsics.
  JPEG top-left Y and the up-positive optical Y are explicitly converted in both the
  forward hand crop and inverse display projection. The holding palm's current
  distance sets the canvas's binocular disparity; it is no longer fixed at 0.5 m.
  This is an approximate common display depth, not a measured depth for each card.
- Between recognition replies, display-only RGB patch matching runs on a small CPU
  image at up to 12 Hz. Independent matching patches must agree before moving a
  corner box. Occluded or ambiguous patches hide the corresponding visual box;
  they do not remove a card from the saved hand or create a played-card event.
  New inference replies restore the exact detected bounds. Motion matching changes
  neither YOLO requests nor the rules/session logic.
- Display age is measured from camera capture, not HTTP response arrival. Frames
  older than 1.5 seconds and out-of-order replies cannot replace newer geometry.
  Calibration or initial holding-hand distance must be available to show the scene
  overlay; the normal recognition pipeline continues independently.
- Run **Tools → AR AI Card Tutor → Check 2D recognition boxes** for isolated Unity
  checks of photo/HUD parity, real Quest lens metadata, physical up/down direction,
  forward/inverse projection, near-hand parallax, synchronized replies, stale-frame
  rejection, image translation/lighting changes and occlusion rejection. The tests
  use no server, paid API, APK build or headset input. Actual Quest alignment and
  runtime performance still need a rebuilt application and an in-headset test,
  especially during fast motion, card tilt or different card depths.
- Explain / Give a hint request a DeepSeek explanation through the PC service. The
  local rules engine remains authoritative. API keys are prompted locally, never
  stored in Unity assets, and no model request is made until an AI button is used.

### PC service and USB

1. Install the Python environment with
   `yolo/uno-recognition-2026-11-20/setup_windows.bat`.
2. Both runnable weights are included in `yolo/uno-recognition-2026-11-20/models/`:
   `best.pt` (baseline) and `best_hand_candidate_20261121.pt` (trained trial).
   No separate model download or Git LFS is required. `weights-manifest.json`
   records file sizes and SHA-256 checksums; the candidate's adjacent JSON model
   card records data credits and evaluation limits. See [`yolo/README.md`](yolo/README.md).
3. Run **one** service launcher. `run_ai_server.bat` and `run_scan_only.bat` default
   to the trained candidate. Set `UNO_MODEL` to the path to `best.pt` to use the
   baseline. Enter a DeepSeek key when using the AI launcher.
4. Connect Quest by USB, allow USB debugging, and run `connect_quest_usb.bat`.
   Repeat the forwarding step after reconnecting USB. The app uses
   `http://127.0.0.1:8000`; changing PC model weights does not require rebuilding the APK.
5. For hand-guided focus, put down the controllers and wait for hand tracking before
   starting a new hand scan. Code/UI updates do require Build And Run again.

Training preparation, training and evaluation scripts are in `tools/`. They use local
data under `data/` and write checkpoints to `training_runs/`; neither is committed.
Only the two explicitly published inference weights are tracked; other `.pt` files
remain ignored.
Private camera captures and local experiment reports under `.debug/` and `output/`
are also excluded. Card-face PNG assets include their CC0 licence and source manifest.

### Validation and remaining limitations

The current hand focus geometry/selection suite has 76 offline checks. Runtime,
editor and Android conditional C# compilation passed locally. The PC API and
recognition geometry have offline regression tests in `tools/test_*.py`.

The trained candidate improves the labels recovered on a development hand photo,
but public-test mAP50-95 regressed. Wild misses and opposite-corner duplicate counts
remain observable. Focus fitting was replayed on a saved Quest frame using a supplied
palm position; the latest adaptive focus still needs an updated-APK device test.
Do not interpret detection count as perfect card recognition. Turn history, automatic
play/draw events and continuous full-game recognition are not implemented.
