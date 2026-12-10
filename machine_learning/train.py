import argparse
from pathlib import Path

import torch
from ultralytics import YOLO
from ultralytics.utils import YAML   # pyyaml isnt in requirements, ultralytics has its own

here = Path(__file__).parent

parser = argparse.ArgumentParser(description="Train the YOLO cell model on one of the dataset folders.")
parser.add_argument("--data", default="datasetv0.5 x 0.7 - really good", help="dataset folder in machine_learning")
parser.add_argument("--model", default="best.pt", help="model to start from")
parser.add_argument("--epochs", type=int, default=50)
args = parser.parse_args()

dataset = here / args.data

# the roboflow data.yaml points to /train/images, which only works on kaggle
# so write a copy with the real paths of this folder
data = YAML.load(dataset / "data.yaml")
data["path"] = str(dataset)
data["train"] = "train/images"
data["val"] = "valid/images"
data.pop("test", None)   # no test folder in these datasets

data_file = here / "runs" / "data.yaml"
data_file.parent.mkdir(exist_ok=True)
YAML.save(data_file, data)

model = YOLO(here / args.model)
model.train(
    data=str(data_file),
    epochs=args.epochs,
    imgsz=800,
    batch=4,
    device=0 if torch.cuda.is_available() else "cpu",   # no nvidia gpu = cpu, a lot slower
    project=str(here / "runs"),
    name="train",
)
