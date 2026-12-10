# Miko Lab

Web app for the Miko microscope. Take a photo on the Pi camera, a YOLO model finds the cells, and the results are saved and measured per dataset.

## Requirements

- .NET 10 SDK
- Python 3.12 (for the ML service)
- Miko on the network as `miko.local` (optional, without it the app uses the pictures in `TestPhotos`)

## Run

```
dotnet watch
```

Open http://localhost:5067 and sign in with `user` / `password`.

The first start also makes `miko.db` (SQLite) and sets up the ML service in `machine_learning/.venv`, which downloads about 1 GB and takes a few minutes. The ML service runs on http://127.0.0.1:8000. To start it by hand instead, run this in a second terminal before `dotnet watch`:

```
.\machine_learning\start.ps1
```

## Train a model

From the `machine_learning` folder, with the `.venv` from the first start:

```
.\.venv\Scripts\python.exe train.py
```

It trains on `datasetv0.5 x 0.7 - really good`, starting from `best.pt`. Use `--data` for another dataset folder, `--model` for another start model and `--epochs` for the number of epochs. The result goes to `machine_learning/runs/train/weights/best.pt`. To use it in the app, copy it to `machine_learning/models/best.pt`. Without an NVIDIA GPU it trains on the CPU, which is a lot slower.

## More

- [GETTING-STARTED.md](GETTING-STARTED.md): step-by-step setup on a new laptop, and what to do when something goes wrong
- [pi-camera/SETUP.md](pi-camera/SETUP.md): setting up the Raspberry Pi camera
- [FRONTEND.md](FRONTEND.md): how the pages are built
