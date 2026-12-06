# Recording the demo

Aim for 60 to 90 seconds, 1080p, no voice needed (add short captions if you like).

## How to record on Windows

- **Xbox Game Bar:** press `Win + G`, then the record button (or `Win + Alt + R`). Files go to `Videos\Captures`.
- **ScreenToGif** (free) if you also want a GIF for the README.

Keep the window maximized and close other apps and notifications.

## Shots, in order

1. **Start.** Show the HMI connected (green dot) and the state "En attente". Tick **Mode simulation** if the LabVIEW program is not running.
2. **Cabin button.** Press **2** in the cabin panel. The button lights, the cabin glides up, the doors open at floor 2 and the lamp goes out.
3. **Landing buttons.** On floor 2, press the landing button for **RDC**. Watch the queue line and the cabin going down.
4. **Stop on the way.** Press **2** in the cabin, then, while it is moving, press the landing button **1 -> RDC** on floor 1. The cabin stops at floor 1, opens, continues to floor 2, then goes to the ground floor.
5. **Emergency stop.** Press **STOP**. Show the red banner and that lamps are cleared. Press **RESET**.
6. **Power loss.** Press **Perte d'alimentation**. Show degraded mode, the battery indicator and the evacuation to the ground floor. Press **RESET**.
7. **LabVIEW side (if used).** End with a few seconds of the LabVIEW front panel next to the HMI.

## Adding it to the repository

- Save the file as `docs/demo/demo.mp4`. GitHub rejects files over 100 MB, so compress it (HandBrake, "Fast 1080p30") if needed.
- To get an inline player in the README: open `README.md` on github.com, click the pencil icon, drag `demo.mp4` into the editor (files up to 10 MB on a free account), then commit. GitHub inserts a link that shows as a player.
- If the file is larger, upload it to YouTube as **Unlisted** and put the link in the README.

## Screenshots

Replace `docs/screenshots/01-overview.png` with a fresh capture of the maximized window (`Win + Shift + S`). Good extra shots, named in the same style:

- `02-queue-stop-on-the-way.png` (cabin between floors, lamps lit)
- `03-emergency-stop.png` (red banner)
- `04-degraded-mode.png` (battery on)
