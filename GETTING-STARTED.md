# Getting started

How to get the Miko project onto a new computer and open it in your browser. You don't need to know anything about programming for this. It takes about 30 minutes, most of it waiting for downloads.

At the end you have the Miko pages open at **http://localhost:5067**, and every change you save shows up in the browser.

This guide is for Windows. On a Mac it works the same, apart from the lines marked **Mac**.

## 1. Install four programs (only once)

| Program | What it is for |
|---|---|
| GitHub Desktop | gets the project onto your computer and sends your changes back to the team |
| .NET 10 SDK | runs the project |
| Visual Studio Code | where you open and change the files |
| Python 3.12 | runs the model that finds the cells, see 3b (the rest the app installs by itself) |

### GitHub Desktop

1. Make an account on [github.com](https://github.com) if you don't have one yet.
2. Send your GitHub username to Hugo, so he can add you to the project. Without that you can still download it, but you can't send your changes back.
3. Download GitHub Desktop from [desktop.github.com](https://desktop.github.com), install it and sign in with your GitHub account.

### .NET 10 SDK

1. Go to [dotnet.microsoft.com/download/dotnet/10.0](https://dotnet.microsoft.com/download/dotnet/10.0).
2. In the **SDK** column, click **Windows x64** under Installers. Take the SDK, not the Runtime.
   **Mac:** pick macOS **Arm64** for a Mac with an M chip, **x64** for an older Intel Mac.
3. Open the file you downloaded and click through the installer.
4. Check that it worked: press the Windows key, type **PowerShell** and open it. Type this and press Enter:

   ```
   dotnet --list-sdks
   ```

   You should see a line that starts with `10.0`. Close PowerShell again.
   **Mac:** use the Terminal app instead of PowerShell.

### Visual Studio Code

1. Download it from [code.visualstudio.com](https://code.visualstudio.com) and install it. The default options are fine.

## 2. Get the project

1. Open GitHub Desktop. Click **File**, then **Clone repository**, then the **URL** tab.
2. Paste this address:

   ```
   https://github.com/hugoantonrigholt/EN14-C3
   ```

3. At **Local path**, pick a folder you can find back, like `Documents\GitHub\EN14-C3`. Don't pick a OneDrive or iCloud folder: they lock files while they sync, and then the project won't start.
4. Click **Clone** and wait until it's done.
5. Pick the branch you work on: click **Current branch** at the top and choose it. For the pages that is **Features/FrontEndFiles** (until it is merged into main).

## 3. Run it in the browser

1. In GitHub Desktop, click **Repository**, then **Open in Visual Studio Code**.
   If it offers a different editor: **File**, **Options**, **Integrations**, set External editor to Visual Studio Code, and try again.
2. In VS Code, click **Terminal** in the menu at the top, then **New Terminal**. A panel opens at the bottom, already in the project folder.
3. Type this and press Enter:

   ```
   dotnet watch
   ```

   The first time it downloads what the project needs, that takes a minute.
4. Wait until you see a line like `Now listening on: http://localhost:5067`.
5. Open your browser and go to **http://localhost:5067**. You see the sign-in page. Sign in with `user` / `password` (or make your own account with Sign up), then you see the Dashboard with the menu on the left.

Leave the terminal running while you work. Save a `.cshtml` or `.css` file (Ctrl+S, **Mac:** Cmd+S), then press F5 in the browser to see the change. The first save after starting can take up to a minute, after that it's about a second.

- If the terminal asks **"Do you want to restart your app?"**, press **a** (always).
- To stop it, click in the terminal and press **Ctrl+C**.
- Next time you only do step 3: open the project in VS Code, open a terminal, `dotnet watch`.

What to do in the pages themselves is in [FRONTEND.md](FRONTEND.md).

**The camera needs no setting.** The Scan page looks for Miko by itself. With Miko connected (the Ethernet cable or the same hotspot) you get the live view, the focus bar and real photos. Without it the page says "No microscope connected" and **Take a test photo** uses a picture from the `TestPhotos` folder, so you can work on the pages anywhere. A new Pi gets set up from the Scan page too (**Set up Miko**), see [pi-camera/SETUP.md](pi-camera/SETUP.md).

## 3b. The ML part (sets itself up)

The model that finds the cells is Ander's Python service in `machine_learning`. You don't set it up or start it yourself: `dotnet watch` does both. The only thing your laptop needs is **Python 3.12** from [python.org/downloads](https://www.python.org/downloads/) (on Windows, tick **Add python.exe to PATH** in the first screen of the installer).

- **The first start** on a laptop makes the folder `machine_learning/.venv` and installs `requirements.txt` in it. That downloads about 1 GB (the model library), so it takes a few minutes; the terminal shows the progress. The pages work meanwhile, photos just get no cells until it's done. The `.venv` folder stays on your laptop, it isn't in git.
- **After that** it starts in a few seconds. It is ready when you see `Uvicorn running on http://127.0.0.1:8000`. Now photos on Scan show the cells, and Measure shows the result. Until then Scan still saves photos, but says "Miko could not look at it yet".
- Stopped halfway, or someone added a package to `requirements.txt`? The next start installs again by itself.
- Rather start it by hand, in its own terminal? Run `.\machine_learning\start.ps1` in a second terminal **before** `dotnet watch`; the app then uses that one. If Windows says running scripts is disabled, run `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned` once and try again.

**No sample at hand?** Press **Demo photo** on Scan. It takes a random picture from the `TestPhotos` folder (malaria smears from the BBBC041 test set, the file name says how many infected cells the dataset counts), with or without Miko, and runs it through the whole flow.

The ML service runs on **http://127.0.0.1:8000** on your own laptop. The camera is also on port 8000, but on Miko (`miko.local:8000`), so they don't get in each other's way.

## 4. Every time you work on it

1. **Before you start:** in GitHub Desktop, click **Fetch origin**, then **Pull origin** if it shows up. Now you have what the others sent.
2. **While you work:** run it as in step 3.
3. **When something works:** GitHub Desktop shows the files you changed. Write a short summary at the bottom left (like "Scan page: live view and button"), click **Commit**, then **Push origin**. Now the others can get it.

Commit small and often, not once at the end of the week.

## 5. The database

Nothing to install. The database is one file, `miko.db` (SQLite), in the project folder. `dotnet watch` makes it the first time, with the lenses (20x, 40x, 100x), the labels, the base model and an account `user` / `password`. Works the same on Windows and Mac.

Each laptop has its own `miko.db`; it isn't in git. To start empty, stop `dotnet watch`, delete `miko.db` and start again. Do the same after someone changes the models in `Models/`, because the file is only made once.

## When something goes wrong

| You see | Do this |
|---|---|
| `dotnet` is not recognized, or command not found | Close the terminal and open a new one. Still there? Restart the computer. Still there? Install the .NET 10 SDK again. |
| `NETSDK1045` ... does not support targeting .NET 10.0 | You have an older .NET. Install the .NET 10 SDK (step 1). |
| Couldn't find a project to run | The terminal is in the wrong folder. In VS Code, **File**, **Open Folder**, pick the `EN14-C3` folder (the one with `Program.cs` in it) and open a new terminal. |
| Address already in use, or Failed to bind to address | `dotnet watch` is already running in another terminal. Stop that one with Ctrl+C, or close VS Code and start again. |
| This site can't be reached | `dotnet watch` isn't running, or it hasn't finished starting. Look at the terminal. |
| "This localhost page can't be found" (404) | You are on a branch without the pages. In GitHub Desktop, **Current branch**, pick Features/FrontEndFiles. |
| `ML service not set up on this laptop` in the terminal | Do step 3b once, or ignore it if this laptop doesn't need to analyse photos. |
| "Miko could not look at it yet" right after starting | The model is still loading. Wait 10 seconds and take the photo again. |
| `[Errno 10048]` or "address already in use" from the ML part | An ML service from earlier is still running. The app then uses that one, so you can ignore it. |
| You saved, but the page didn't change | Is `dotnet watch` still running? Press F5, or Ctrl+F5 after a CSS change. Right after starting, the first change can take up to a minute. |

Still stuck? Copy the red text from the terminal and send it to Hugo or Marcos.
