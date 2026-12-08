"""Trains the starch granule model.

    python train.py <folder from make_dataset.py>
    python train.py <folder with our Miko photos> --start-from <the best.pt of the first run>

First run = the public dataset. Second run = fine-tune that model on our own labelled
Miko photos. Each run prints where its best.pt ends up (runs/segment/.../weights/best.pt).
Without a graphics card this is slow: use Google Colab (free GPU) for the first run.
"""

import argparse
from pathlib import Path

from ultralytics import YOLO

parser = argparse.ArgumentParser()
parser.add_argument("dataset", type=Path)
parser.add_argument("--start-from", default="yolo11n-seg.pt")
parser.add_argument("--epochs", type=int, default=50)
args = parser.parse_args()

model = YOLO(args.start_from)
model.train(
    data=str(args.dataset / "data.yaml"),
    epochs=args.epochs,
    imgsz=1024,  # granules are small, 640 loses the little ones
    batch=-1,    # -1 = as many pictures at once as the memory allows
)
