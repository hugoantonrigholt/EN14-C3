"""Runs the starch model on a folder of Miko photos: prints the granule count per photo
and saves each photo with the outlines drawn in, so you can check them by eye.

    python try_photos.py <best.pt> <folder with miko photos> <folder for the results>
"""

import argparse
from pathlib import Path

import cv2
from ultralytics import YOLO

from prep import prep

parser = argparse.ArgumentParser()
parser.add_argument("model", type=Path)
parser.add_argument("photos", type=Path)
parser.add_argument("results", type=Path)
args = parser.parse_args()

model = YOLO(str(args.model))
args.results.mkdir(parents=True, exist_ok=True)

for photo in sorted(args.photos.iterdir()):
    img = cv2.imread(str(photo))
    if img is None:
        continue  # not a picture
    ready = cv2.cvtColor(prep(img, brightfield=True), cv2.COLOR_GRAY2BGR)  # yolo wants 3 channels
    result = model.predict(ready, imgsz=1024, conf=0.25, verbose=False)[0]

    print(f"{photo.name}: {len(result.boxes)} granules")
    cv2.imwrite(str(args.results / photo.name), result.plot(line_width=1, labels=False))
