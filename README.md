# AvatarOverlay

The avatar from WindowsDesktopScene on its own, as a transparent overlay on your real Windows desktop:
no 3D desktop, no room. She stands on your taskbar and can land on top of your app windows; clicks pass
through to the desktop everywhere except on her and her menus.

## First open

1. Open this folder in Unity Hub with the same Unity version as WindowsDesktopScene (6000.6.11f1).
2. Wait for the first import (the Mate Engine animations are ~800 MB, so this takes a while).
3. When the scripts have compiled, the project sets itself up and builds `Assets/Avatar/AvatarOverlay.unity`
   (Console: "[Avatar Overlay] Built ..."). It also sets the player options the overlay needs:
   Direct3D 11 only, flip-model swap chain off, run in background, a non-resizable window, no splash screen.
   If the scene didn't appear, use **Tools > Avatar Overlay > Rebuild Scene**.

## Seeing the overlay

The transparent, click-through window only works in a **build**: File > Build Profiles > Windows > Build.
In the editor's Play mode you see her over the camera's background instead.

## Using it

- **Right-click her** for the menu: Dance, Chibi, Chat, Walk, and **Settings** (choose your .vrm avatar,
  frame rate, gamma, sounds, chat thinking, and **Exit**). Esc opens Settings too while the overlay has focus.
- **Drag** her anywhere; drop her on the taskbar or on top of a window. On a window she sits or lies down,
  rides along when you move it, and falls off when it's closed, minimised or covered.
- **Head pats** (rub her head) and her voices work as in the desktop scene.
- **Chat** needs Ollama running, as before.

## Settings on the camera (TransparentOverlay)

- **Screen Height Units**: her size. The screen is this many world units tall and she is about 4, so bigger = smaller.
- **Transparency**: if a build shows a **black background** instead of your desktop, switch from
  PerPixelAlpha to **ColorKey** (one colour made invisible; harder edges).
- **Always On Top**, **Click Through**, **Hide From Taskbar** (then quit from Settings > Exit).

## What's in here

- `Assets/Avatar/Scripts`: copies of WindowsDesktopScene's scripts (the avatar, her menu, chat, settings
  menu and their helpers; the desktop-only ones are unused). Changes from the originals: the settings menu
  hides desktop-only options in the overlay and opens from her menu; her menu has a Settings icon; the
  pointer position can come from Windows; her screen limits can be set; outside windows can be added for
  her to land on; bloom is off (it would hide the see-through background).
- `Assets/Avatar/Overlay`: `TransparentOverlay` (the window, camera and click-through) and `WindowLedges`
  (your app windows' top edges).
- `Assets/Avatar/Editor`: `OverlaySceneBuilder` (scene and player settings), `ProjectBootstrap`, shader stripping.
- `Assets/Avatar/MateEngine`: the animations, voices, sounds and particles.
