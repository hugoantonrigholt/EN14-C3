# Miko camera plan: colour correction and what is left

Version 0.2, 1 December 2026 (week 13): calibration step specified. Owner: Hugo. This is a plan, nothing in it is built yet.

## Where the camera is now

The camera server (`pi/stream.py`) already does three of the things a microscope camera needs. **The light lock** fixes exposure, gain and white balance on an empty part of the slide, and saves them in `lock.json` so photos match after a restart. **The focus bar** gives a live sharpness score and tells the user to keep turning or turn back, which is all the software can do for focus on the manual OpenFlexure. **Every still carries its settings** (sharpness, exposure, gain, colour gains, time) as headers, so the back end gets them with the photo.

**What is missing is colour correction.** With the lens taken off, the IMX219 sensor makes the edges of the picture darker and a different colour than the middle, even when the light is perfectly even. Bowman et al. (2020) show that this comes from the sensor's microlenses and that it can be fixed inside the camera pipeline with a custom lens shading table, made from one photo of an empty, evenly lit field. The same paper shows that the table fixes brightness and colour cast but **not the loss of colour saturation at the edges**; that needs a colour unmixing step afterwards, as post-processing on the saved image.

## What we will change

**A Miko tuning file.** We now load the stock `imx219_noir.json`. We copy it to `miko_imx219_noir.json` and change three sections, following how OpenFlexure builds its own tuning files (OpenFlexure, n.d.). In `rpi.alsc` the colour shading tables (Cr and Cb) are replaced by tables calibrated on Miko, the luminance table becomes flat, `n_iter` goes to 0 so the camera stops adapting the tables itself, and the colour temperature is set to 1234 while uncalibrated and 5000 after calibration, so the file shows whether it was calibrated. In `rpi.geq` the offset goes to 65535, which turns off adaptive green equalisation. **We keep the NoIR colour matrix (`rpi.ccm`)** instead of OpenFlexure's, because their matrix is made for the normal V2 camera with an infrared filter, and ours has none.

**A calibration step.** A new `/calibrate` address on the server, used once per build and again after the lamp or the lens changes. The user moves to an empty part of the slide, the server locks the light, takes a white photo, averages it into the table grid of the stock file (check the grid size there before writing any code), turns it into gain tables, writes them into the Miko tuning file and sets the colour temperature to 5000. **picamera2 only reads the tuning file when the camera opens**, so after writing it the server has to stop the camera, open it again with the new file and put the light lock back.

## The calibration step, ready to build

This section is the build spec for `/calibrate`. It follows OpenFlexure's v3 code (`picamera_recalibrate_utils.py` and `picamera_tuning_file_utils.py`, OpenFlexure, 2025), written again in our own words; their code is GPL-3.0, so **we do not copy it**, we follow its steps.

**What goes in and what comes out.** The user puts Miko on an empty, evenly lit part of the slide and presses "Calibrate" on the camera page, which sends a POST to `/calibrate`. The server answers with JSON: `ok`, the date, and how uneven the field was before (the darkest grid cell as a share of the brightest, per colour). It also writes `miko_imx219_noir.json` next to `stream.py`, the same way `lock.json` is stored.

**Order, as OpenFlexure's `full_auto_calibrate` does it.** First a flat table is loaded and the camera reopened, so an old calibration can't affect the new one. Then the exposure is set from the raw picture, green equalisation and contrast enhancement are turned off (step 5's geq and contrast changes), the shading tables are measured and written, and the colour gains come from the tables.

**Step 1, expose on the raw picture.** The white photo is taken as a **raw** frame (`raw={"format": "SBGGR10"}` in a still configuration), so nothing the camera pipeline does to colour is in it yet. Auto exposure and auto white balance are off and the gain stays at 1. The exposure is tuned until the brightest part of the raw frame (99.9th percentile, so one hot pixel can't decide it) sits at **400 out of 1023** after taking off the black level of **64**. That is bright enough to be far above the noise and far from clipping. OpenFlexure uses exactly these numbers for the IMX219. One raw frame is enough; the grid averaging below removes the noise.

**Step 2, split the colours.** The IMX219 sensor has a Bayer pattern of blue, green, green, red (BGGR). Taking every second pixel from offsets (0,0), (0,1), (1,0) and (1,1) gives four smaller pictures: blue, green, green, red. The black level of 64 is taken off each.

**Step 3, average into the grid.** The Pi 4's lens shading tables are **16 wide and 12 high, 192 numbers** each, the same in the stock `imx219_noir.json` and in OpenFlexure's code. Each colour picture is cut into 16 × 12 blocks and every block becomes its mean. Green is the mean of the two green pictures.

**Step 4, turn the grid into tables.** Three tables come out. The **luminance table** is the brightest green cell divided by each green cell, so the dark corners get boosted up to the middle. The **Cr table** is green divided by red per cell, and the **Cb table** is green divided by blue per cell, so every cell ends up with the same colour as the middle. Numbers are rounded to 3 decimals.

**Step 5, write the tuning file.** Copy the stock `imx219_noir.json` (version 2.0, target bcm2835) and change only these keys in `rpi.alsc`: `n_iter` from 100 to 0 (the camera stops adapting the tables itself), `luminance_strength` from 0.7 to 1.0 (use the whole correction), `luminance_lut` becomes our luminance table, and `calibrations_Cr` and `calibrations_Cb` each become **one** entry `{"ct": 5000, "table": [...]}` instead of the stock three (3000, 3850 and 6000 K). In `rpi.geq`, `offset` goes from 204 to 65535. In `rpi.contrast`, `ce_enable` goes to 0, so the camera stops changing the contrast per picture depending on what is in view and every sample gets the same brightness curve. `rpi.ccm` stays the NoIR one. **`rpi.awb` and `rpi.agc` stay as they are**: OpenFlexure strips them because their exposure is never automatic, but our light lock uses auto exposure and auto white balance to settle first. Everything else (black level, defect pixels, noise, denoise, sharpen) stays stock.

**Step 6, reopen the camera.** picamera2 only reads the tuning file when the camera opens, and OpenFlexure found that even a new `Picamera2` object can keep the old file unless the camera manager is made again. So: take `camera_lock`, `camera.close()`, `del Picamera2._cm`, `gc.collect()`, then a new `Picamera2(tuning=...)` with the Miko file, configure it with `stream_config` and start it. The focus thread already retries when the camera is gone, so it picks the new one up by itself.

**Step 7, white balance from the tables, then lock again.** The Pi's image processor divides each Cr and Cb table by its own smallest value, so the tables only fix the corners and the overall colour has to come from the colour gains. OpenFlexure's v3 code sets those gains straight from the tables: red gain = the smallest number in the Cr table, blue gain = the smallest number in the Cb table (`get_colour_gains_from_lst`). So after the reopen the server turns auto white balance off, sets `ColourGains` to those two numbers, runs only the exposure part of the existing lock on the same empty field, and saves the new `lock.json`. **No auto white balance after calibrating**, otherwise the gains drift with what is in view.

**On start-up.** If `miko_imx219_noir.json` exists, `stream.py` loads it instead of the stock file, so the calibration survives a restart. `/info` gets `calibrated: true/false`, true when the alsc colour temperature is 5000 (1234 or the stock file means not calibrated).

**How we know it worked.** On an empty field after calibration, the darkest of the 16 × 12 cells is **at least 90 %** of the brightest in every colour, where it was far less before. The corners no longer look a different colour from the middle.

**Changes to `stream.py`, as a list of pieces.** A `raw_white_frame()` for steps 1 and 2, a `shading_tables()` for steps 3 and 4, a `write_tuning()` for step 5, an `open_camera()` that both start-up and step 6 use, the `/calibrate` route that runs them in order, and a "Calibrate" button on the page next to "Lock light".

**Calibration in the photo record.** Each still gets one more header, `X-Calibrated`, with the date of the last calibration (empty if never). Marcos stores it with the photo, so a dataset can leave out photos taken before calibration. Ander checks whether YOLO still finds the same cells on calibrated photos, because the colours the model was trained on change.

**Colour unmixing, after the showcase.** The saturation fix from Bowman et al. (2020) is post-processing, not needed for the MVP. It goes into the plan for after 9 December.

## Planning

| Week | What | Who |
|---|---|---|
| 13 (Tue 1 Dec) | Done: read OpenFlexure's recalibration code and the stock tuning file, calibration spec written (section above) | Hugo |
| 13 (Thu 3 Dec) | Build steps 1 to 5: raw white frame, 16 × 12 tables, `miko_imx219_noir.json` | Hugo |
| 13 (Thu 3 Dec) | Add a `calibrated_at` column to the photo table, filled from the `X-Calibrated` header | Marcos |
| 13 (Fri 4 Dec) | Build steps 6 and 7 (camera reopen, new lock), the `/calibrate` route and button, and the `X-Calibrated` header | Hugo |
| 13 (Fri 4 Dec) | Take 10 photos of a test slide before calibration, as the baseline | Ander |
| 14 (Mon 7 Dec) | Calibrate on Miko, check an empty field is even from middle to corner, take the same 10 photos | Hugo |
| 14 (Mon 7 Dec) | Run YOLO on both sets of 10 and compare what it finds | Ander |
| 14 (Tue 8 Dec) | MVP works end to end with a calibrated camera, fallback to the stock file if calibration breaks something | Hugo |
| 14 (Wed 9 Dec) | Showcase | Everyone |
| 15 | Colour unmixing as post-processing on saved stills (Bowman et al., 2020) | Hugo |

In week 13 the calibration spec is written on Tuesday, Hugo builds the white photo, the tables and the Miko tuning file on Thursday, and the camera reopen and the calibrate route on Friday. In the same week Marcos adds the calibration date to the photo table and Ander takes a baseline of ten uncalibrated photos. On Monday of week 14 Hugo calibrates Miko and takes the same ten photos again, and Ander compares what YOLO finds on both sets. On Tuesday 8 December the MVP has to work end to end with the calibrated camera, with the stock file as a fallback, ready for the showcase on Wednesday 9 December. Colour unmixing is left for week 15.

## Sources

Bowman, R., Vodenicharski, B., Collins, J., & Stirling, J. (2020). Flat-field and colour correction for the Raspberry Pi camera module. *Journal of Open Hardware, 4*(1). https://doi.org/10.5334/joh.20

OpenFlexure. (2025). *OpenFlexure microscope server* (Version 3) [Source code, GPL-3.0]. GitLab. https://gitlab.com/openflexure/openflexure-microscope-server/-/tree/v3/src/openflexure_microscope_server/things/camera

OpenFlexure. (n.d.). *Picamera tuning files* [Developer documentation]. OpenFlexure Microscope Server. Retrieved December 1, 2026, from https://git.fa-fo.de/rahix/openflexure-microscope-server/src/branch/fafo/apidocs/dev/picamera-tuning-files.md
