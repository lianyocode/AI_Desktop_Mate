# AI Desktop Mate

AI Desktop Mate is a Windows companion built with Unity. Drag a VRM character onto your taskbar or the top of an open window. Your companion moves with the window, and clicks on empty space pass through to the desktop.

![AI Desktop Mate standing on the Windows taskbar beside the “Talk to me!” chat box](docs/mate.png)

[![Download](https://img.shields.io/badge/Download-Windows%20v1.0-blue?style=for-the-badge&logo=windows)](https://github.com/lianyocode/AI_Desktop_Mate/releases/tag/v1.0)


## Chat with a local model

Install and start [Ollama](https://ollama.com/). If you don’t have a model yet, open PowerShell and run this command.

```powershell
ollama pull qwen3.5:4b
```
Qwen 3.5 4B is recommended because it's a small model that supports text, vision and reasoning.
Right-click your companion, select **Chat**, and type a message. The app connects to `http://127.0.0.1:11434` by default. If chat can’t find a model, run `ollama list` to check which models are installed.

Check the box beside the Screen icon to send a screenshot of your desktop along with your text message.


## Build and run

You’ll need Windows, Unity **6000.6.11f1** with Windows build support, and a **.vrm** character file. The repository doesn’t include a character model. Ollama is optional and only needed for chat.

1. Open the repository root in Unity Hub. Let Unity finish importing the animations and compiling the scripts.
2. Open [AvatarOverlay.unity](Assets/Avatar/AvatarOverlay.unity). If the scene is missing, choose **Tools → Avatar Overlay → Rebuild Scene**.
3. Go to **File → Build Profiles**, select **Windows**, and choose **Build**. Use a separate output folder.
4. Create an `avatars` folder beside the built `.exe`. Put your `.vrm` file directly inside it. The app skips subfolders.
5. Run the executable. On first launch, the app picks an available avatar. If it finds none, it opens **Settings → Avatar**.

Unity Play mode shows the camera background. Run the Windows build to test transparency and click-through.


## Controls

| Action | How |
| --- | --- |
| Move your companion | Drag the character and release on the taskbar or a window’s top edge. |
| Open the menu | Right-click the character to choose **Dance**, **Chibi**, **Chat**, **Walk**, or **Settings**. |
| Give a head pat | Rub the pointer over the character’s head. |
| Switch characters | Open **Settings → Avatar** and select a thumbnail. After adding files, reopen the tab to refresh it. |
| Adjust frame rate, gamma, or sound | Open **Settings** from the menu or press **Esc** while the overlay has focus. |
| Quit | Choose **Settings → Exit**. |

On a window ledge, your companion can sit or lie down. If you minimize, close, or cover the window, the character falls back to the taskbar.

## Troubleshooting

- **No character appears.** In **Settings → Avatar**, click **Open avatars folder** to check the exact directory. In the Unity editor, the default location is `avatars` in the project root.
- **The background is black in the Windows build.** Select the scene camera and change **TransparentOverlay → Transparency** from **PerPixelAlpha** to **ColorKey**, then rebuild. ColorKey can produce sharper edges.
- **The character is too large.** Increase **Screen Height Units** on the camera’s **TransparentOverlay** component. Decrease it to make the character larger.

## Project layout

| Folder | Contents |
| --- | --- |
| [Overlay](Assets/Avatar/Overlay) | Windows transparency, click-through behavior, and window ledges |
| [Scripts](Assets/Avatar/Scripts) | VRM loading, character interactions, menus, and chat |
| [Editor](Assets/Avatar/Editor) | Scene generation, player settings, and shader stripping |
| [MateEngine](Assets/Avatar/MateEngine) | Animations, voices, sounds, and particle effects |
