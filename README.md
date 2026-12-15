# Aurora Startup Fix (AuroraPatch mod)

**Targets Aurora C# 3.3.1.** (Hard-coded to 3.3.1 obfuscated names; will not work on other Aurora builds if those internal names change.)

Runs the startup initialization steps from Aurora's own `Main` entry point that **AuroraPatch** skips when launching the game—ensuring custom UI theme colours (`AuroraConfig.xml`) load properly and internal startup flags/counters are initialized so all windows and buttons behave identically to a normal direct launch.

| Startup Step | Vanilla Direct Launch | AuroraPatch Without Mod | With Aurora Startup Fix |
|---|---|---|---|
| **Theme Colours (`AuroraConfig.xml`)** | Loaded (`l4.h()`) | Skipped (reverts to default colours) | **Loaded** (and verified in log) |
| **Startup Counter (`l4.ad`)** | Increments to `25` | Remains `24` (breaks some Naval Org buttons) | **Incremented (`23` → `24` before window load)** |
| **"Started Normally" Flag (`l4.d(true)`)** | Set to `true` | Unset (some window handlers ignore clicks) | **Set to `true`** |
| **Culture (`en-GB`)** | Set | Set by AuroraPatch | **Enforced on active thread** |

> [!CAUTION]
> **Do not report bugs on a modded save file.** Never submit bug reports to the Aurora developer using a save file created or played with this (or any other) mod installed.

## What problem it solves

When you launch Aurora through `AuroraPatch.exe`, AuroraPatch constructs and opens the main game window directly instead of calling Aurora's normal entry point (`l5.a`). Because that entry point is bypassed, several critical initialization steps never run:

- **`AuroraConfig.xml` is never read**, leaving your custom UI theme colours stuck on Aurora's built-in defaults (even though custom icons still load elsewhere).
- **Internal startup checks remain unset**, causing certain UI buttons in the Naval Organization window and handlers in other windows (`bj` and `g9`) to silently do nothing.

This mod executes those exact skipped steps in Aurora's original sequence right before the main window is created.

## Install

1. Ensure **AuroraPatch** is already installed in your Aurora folder (providing `AuroraPatch.exe` and `0Harmony.dll`).
2. Download the release `.zip` and extract it into `<Aurora>\Patches\` so that `AuroraStartupFix.dll` sits inside `<Aurora>\Patches\AuroraStartupFix\`.
3. Launch Aurora via `AuroraPatch.exe`.
4. Check the AuroraPatch log to confirm your theme loaded (it will print a comparison of the `Background` RGB values from `AuroraConfig.xml` against what Aurora actually applied).

## Building from source

If you prefer to compile the mod yourself:

1. Ensure the **.NET Framework 4.8 targeting pack** and **.NET SDK** are installed.
2. Clone or download this repository, open a terminal in the project folder, and run:
   ```powershell
   dotnet build -c Release -p:AuroraRoot="C:\Path\To\Aurora"