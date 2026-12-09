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
- **Start Live** shows the first valid outside-discard reading immediately.
  Three consecutive valid replies confirm each hand appearance or disappearance;
  provisional new cards are withheld. Five agreeing discard readings confirm
  the rule basis and start a user turn, including initial recognition and the user's own
  newly played table card. The experiment keeps only one table card visible.
- One legal card must be missing, with no simultaneous addition/replacement, for three
  consecutive valid replies before a play is recorded. Broad occlusion keeps the verified hand.
  The user's latest three plays are rendered as overlapping card faces; external table
  changes never enter that history. Newly seen cards appear only after three consecutive matching replies.
- Wilds use the existing colour wheel and Confirm button inside Live. A held Wild leaving the hand does not open the wheel;
  a table Wild asks immediately when recognized. **Clear Live** resets its hand,
  table, play history, evidence and turn. Manual Scan/Confirm remains independent.
- Verified table changes can recover a delayed legal hand play after three absence replies,
  even while unrelated old losses remain unresolved. Legality is frozen before the top changes;
  one table event consumes at most one held copy and never charges a penalty twice.
  **Sync hand (N)** aligns a three-reply stable hand while retaining the table and play history.
- See [current Live flow](docs/live_flow_20261208.md) for admission, turn and colour details.
  Build And Run and Quest validation remain manual.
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
