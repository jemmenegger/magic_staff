# Magic Staff

Unity VR project for magic staff / wand tracking on Meta Quest using OpenXR and the Meta XR SDK.

## Requirements

- [Unity 6000.5.5f1](https://unity.com/releases/editor/whats-new/6000.5.5)
- Meta Quest headset (Android build target)
- [Git LFS](https://git-lfs.com/) (required for binary assets)

## Getting Started

1. Clone the repository with LFS enabled:

   ```bash
   git clone https://github.com/jemmenegger/magic_staff.git
   cd magic_staff
   git lfs install
   git lfs pull
   ```

2. Open the project in Unity Hub using editor version **6000.5.5f1**.

3. Copy local dev settings (optional, for Immersive Debugger):

   ```bash
   cp Assets/Resources/DevAgentSettings.asset.example Assets/Resources/DevAgentSettings.asset
   ```

   Then fill in your local `serverAddress` and `accessToken` values.

4. Copy Wit.ai voice settings (required for "summon" voice command):

   ```bash
   cp Assets/Voice/MagicStaffWitConfiguration.asset.example Assets/Voice/MagicStaffWitConfiguration.asset
   ```

   Paste your [Wit.ai](https://wit.ai) **Server Access Token** into `_clientAccessToken`. Create intents `vocare` and `fulminis_ictus` with utterances like "vocare" and "fulminis ictus", then **Train & Publish**.

5. Open `Assets/StaffTrackingTest.unity` and build for Android (Quest). Grant microphone permission on first run.

For Quick Lightning, give the staff a short forward jab followed by a light pullback.

## Project Structure

| Path | Description |
|------|-------------|
| `Assets/Scenes/` | Main scenes |
| `Assets/Test/` | Wand/staff 3D models and textures |
| `Assets/XR/` | OpenXR configuration |
| `Assets/Oculus/` | Meta/Oculus project settings |
| `Assets/Plugins/Android/` | Android manifest overrides |
| `Packages/manifest.json` | Unity package dependencies |

## Key Packages

- Meta XR SDK (`com.meta.xr.sdk.all`)
- Universal Render Pipeline
- OpenXR
- Unity Input System

## Git LFS

Large binary files (models, textures, audio, etc.) are tracked with Git LFS. After cloning, verify LFS is working:

```bash
git lfs status
```

## License

Private project — all rights reserved unless otherwise specified.
