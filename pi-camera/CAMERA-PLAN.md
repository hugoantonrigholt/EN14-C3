# Miko camera plan: what is built and what is left

Version 0.3, 1 December 2026 (week 13): colour correction, hardware stream and Update Pi built, tested on a laptop with a fake camera, not yet on Miko. Owner: Hugo.

| Version | Date | What changed |
|---|---|---|
| 0.1 | 1 Dec 2026 | First plan: what the camera does and what is missing |
| 0.2 | 1 Dec 2026 | Calibration step specified from OpenFlexure's code |
| 0.3 | 1 Dec 2026 | Built: calibration, hardware stream, server that always starts, Update Pi, Scan page without settings |

## Where the camera is now

The camera server (`pi/stream.py`) does everything a microscope camera needs for the MVP, and the web app's **Scan page is its only screen**: the server itself has no page, it answers with pictures and JSON. **The light lock** fixes exposure, gain and white balance on an empty part of the slide and saves them in `lock.json`, so photos match after a restart. **The focus bar** gives a live sharpness score and tells the user to keep turning or turn back, which is all software can do for focus on the manual OpenFlexure. **Every still carries its settings** (sharpness, exposure, gain, colour gains, time) as headers, and the back end now saves the sharpness with each photo.

**Colour correction is built in.** With the lens taken off, the IMX219 sensor makes the edges of the picture darker and a different colour than the middle, even when the light is perfectly even. Bowman et al. (2020) show that this comes from the sensor's microlenses and that a custom lens shading table, made from one photo of an empty, evenly lit field, fixes it inside the camera pipeline. **Calibrate colour** on the Scan page does that: it takes one raw photo of the empty slide, averages each colour into the 16 × 12 grid the Pi 4 uses, turns that into a brightness table and two colour tables, and writes them into `miko_imx219_noir.json`, a copy of the stock NoIR tuning file. It follows the steps of OpenFlexure's own calibration (OpenFlexure, 2025; OpenFlexure, n.d.), written in our own words because their code is GPL-3.0. After calibrating, the light lock takes its white balance from the tables instead of from auto white balance. The same paper shows the table does **not** fix the loss of colour saturation at the edges; that needs colour unmixing as post-processing, which is left for after the showcase.

## How it runs

**The server always starts.** The camera opens in the background and is tried again every 5 seconds when it fails. Until it works, every address that needs the camera answers with the reason, so the Scan page can show what is wrong instead of the browser only saying "connection refused". **The stream** comes from the Pi 4's own JPEG chip and is shared by everyone watching, with the CPU as a fallback.

**No ssh after the first install.** The Scan page compares a fingerprint of the Pi's `stream.py` with the laptop's copy. When they differ, **Update Pi** sends the laptop's copy; the Pi checks it for typos, keeps the old one as `stream.py.old`, swaps it in and restarts through its service. Calibrate colour restarts the same way, because the camera only reads a tuning file when it opens.

**No settings per laptop.** The old `Camera:Mode` switch is gone. The Scan page asks the Pi every few seconds whether it is there: with Miko it shows the live view and takes real photos, without Miko it says so and takes test photos from the `TestPhotos` folder. A real photo never silently becomes a test photo. Photos are saved with the lens chosen on the page, which starts at the lens of the sample's latest photo.

## What is still open

**Testing on Miko.** All of the above was tested on a laptop with a fake camera (19 checks: start without a camera, the camera coming back, the 503 answers, Update Pi refusing a typo and accepting good code, the restart, calibration writing 192-value tables). Three things can only be checked on the real Pi: the hardware JPEG encoder, the raw `SBGGR10` photo, and whether the corners look even after calibrating.

**Calibration in the photo record.** The photo table does not yet say whether a photo was taken before or after calibrating. Marcos adds a column and the back end fills it from `/info`'s `calibrated_at`.

**YOLO on calibrated photos.** Calibrating changes the colours the model sees, so Ander checks whether YOLO still finds the same cells.

## Planning

| Week | What | Who |
|---|---|---|
| 13 (Tue 1 Dec) | Done: calibration, hardware stream, server that always starts, Update Pi, Scan page without settings, tested with a fake camera | Hugo |
| 13 (Thu 3 Dec) | Copy `stream.py` to Miko one last time by hand, check the stream and Update Pi | Hugo |
| 13 (Thu 3 Dec) | Add a `calibrated_at` column to the photo table | Marcos |
| 13 (Fri 4 Dec) | Take 10 photos of a test slide before calibration, as the baseline | Ander |
| 13 (Fri 4 Dec) | Calibrate on Miko, check an empty field is even from middle to corner, take the same 10 photos | Hugo |
| 14 (Mon 7 Dec) | Run YOLO on both sets of 10 and compare what it finds | Ander |
| 14 (Mon 7 Dec) | Fill `calibrated_at` when a photo is saved | Marcos |
| 14 (Tue 8 Dec) | MVP works end to end on Miko; if calibration hurts YOLO, delete the Miko tuning file to go back to the stock colours | Hugo |
| 14 (Wed 9 Dec) | Showcase | Everyone |
| 15 | Colour unmixing as post-processing on saved stills (Bowman et al., 2020) | Hugo |

The camera code was finished on Tuesday 1 December and tested on a laptop with a fake camera. On Thursday Hugo copies it to Miko one last time by hand, after which every update goes through the Update Pi button, and Marcos adds the calibration date to the photo table. On Friday Ander takes ten baseline photos of a test slide, and Hugo then calibrates Miko and takes the same ten photos again. On Monday of week 14 Ander compares what YOLO finds on both sets, and Marcos fills in the calibration date when a photo is saved. On Tuesday 8 December the MVP has to work end to end on Miko, with the stock colours as a fallback if calibration hurts the model, ready for the showcase on Wednesday 9 December. Colour unmixing is left for week 15.

## Sources

Bowman, R., Vodenicharski, B., Collins, J., & Stirling, J. (2020). Flat-field and colour correction for the Raspberry Pi camera module. *Journal of Open Hardware, 4*(1). https://doi.org/10.5334/joh.20

OpenFlexure. (2025). *OpenFlexure microscope server* (Version 3) [Source code, GPL-3.0]. GitLab. https://gitlab.com/openflexure/openflexure-microscope-server/-/tree/v3/src/openflexure_microscope_server/things/camera

OpenFlexure. (n.d.). *Picamera tuning files* [Developer documentation]. OpenFlexure Microscope Server. Retrieved December 1, 2026, from https://git.fa-fo.de/rahix/openflexure-microscope-server/src/branch/fafo/apidocs/dev/picamera-tuning-files.md
