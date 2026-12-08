"""Turns a Roboflow export (format: YOLOv8, instance segmentation) into a training set:
every picture goes through prep(), and gran_A / gran_B become one class "granule"
(without the polarising film Miko can't see the cross that tells them apart).

    python make_dataset.py <roboflow export folder> <new folder>
    python make_dataset.py <export of our own Miko photos> <new folder> --brightfield
"""

import argparse
import shutil
from pathlib import Path

import cv2

from prep import prep

parser = argparse.ArgumentParser()
parser.add_argument("source", type=Path)
parser.add_argument("target", type=Path)
parser.add_argument("--brightfield", action="store_true", help="the pictures are Miko photos")
args = parser.parse_args()

count = 0
for split in ("train", "valid", "test"):
    images = args.source / split / "images"
    if not images.exists():
        continue  # roboflow leaves out empty splits
    (args.target / split / "images").mkdir(parents=True, exist_ok=True)
    (args.target / split / "labels").mkdir(parents=True, exist_ok=True)

    for picture in images.iterdir():
        img = cv2.imread(str(picture))
        if img is None:
            continue
        cv2.imwrite(str(args.target / split / "images" / picture.name), prep(img, args.brightfield))

        label = args.source / split / "labels" / (picture.stem + ".txt")
        lines = label.read_text().splitlines() if label.exists() else []
        # first number on each line is the class: make it 0 for every granule
        lines = ["0 " + line.split(" ", 1)[1] for line in lines if " " in line]
        (args.target / split / "labels" / (picture.stem + ".txt")).write_text("\n".join(lines))
        count += 1

# yolo needs a data.yaml that says where the pictures are
(args.target / "data.yaml").write_text(
    f"path: {args.target.resolve().as_posix()}\n"
    "train: train/images\n"
    "val: valid/images\n"
    "names:\n"
    "  0: granule\n"
)
print(f"{count} pictures written to {args.target}")
