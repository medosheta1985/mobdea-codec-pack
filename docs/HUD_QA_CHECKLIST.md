# Floating Player HUD — QA checklist

## Architecture/scoping

The libmpv video is a native `HwndHost`. WPF airspace means a WPF control in the
same HWND cannot paint above it, so the HUD is implemented as an **owned,
non-topmost** Popup anchored to the video inside `MainWindow`. It is not an
application `Topmost` window. The HUD and fullscreen top toolbar are closed on:

- main-window minimize
- main-window hide (`IsVisibleChanged`)
- focus moving to another process
- file/network/media-info modal opening
- player view unload

They open only when the main window is visible and this process owns the
foreground, and the pointer enters the video/seek interaction area.

## Controls

| Control | Binding/command | Expected runtime result |
|---|---|---|
| Previous | `PreviousCommand` | Previous playlist item; only enabled when >1 item |
| Step back | `StepBackCommand` | Moves one frame back and pauses |
| Play/Pause | `PlayPauseCommand` | Toggles playback; icon changes with `IsPlaying` |
| Step forward | `StepForwardCommand` | Moves one frame forward and pauses |
| Next | `NextCommand` | Next playlist item; only enabled when >1 item |
| Stop | `StopCommand` | Stops playback and resets state |
| Speed − | `DecreaseSpeedCommand` | 0.25× steps down, minimum 0.25× |
| Speed + | `IncreaseSpeedCommand` | 0.25× steps up, maximum 4× |
| Audio delay −/+ | delay commands | ±50 ms, displayed with sign |
| Subtitle delay −/+ | delay commands | ±50 ms, displayed with sign |
| A | `MarkACommand` | Sets loop start at current time |
| B | `MarkBCommand` | Sets loop end and activates A–B |
| A–B | `ClearAbCommand` | Clears loop; enabled only when active |
| Volume | two-way `Volume` binding | Live engine volume 0–130 |
| Seek | two-way `Position` + click/drag handlers | Click seeks immediately; drag updates continuously |
| MediaInfo | `ToggleInfoCommand` | Opens inspector overlay; HUD closes |
| Playlist | `TogglePlaylistCommand` | Shows/hides playlist, including fullscreen |
| Fullscreen | `FullscreenCommand` | True monitor fullscreen / restore |

## Hit-test audit (HUD first-click fix)

The following conflicts were found and resolved:

1. **HUD closed itself on the activation click.** `Owner_OnActivated` closed both
   overlays. Clicking a HUD button can activate the owner window, so the first
   click was consumed by hiding the HUD before the button processed it.
   Resolution: activation no longer closes the HUD; it is closed only on
   deactivation to another process, minimize, hide, or an explicit overlay.
2. **Slider template page-step commands.** The custom `Slider.Mobdea` template
   used `RepeatButton Command="Slider.IncreaseLarge/DecreaseLarge"`. After the
   click-to-point handler set the exact value, the RepeatButton applied another
   page step. Resolution: removed those commands and placed a dedicated
   transparent `SeekHitSurface` over the timeline. The visual `SeekSlider` is
   `IsHitTestVisible="False"`; every click/drag goes to the hit surface, which
   computes the exact ratio and captures the mouse.
3. **Volume track click.** The volume slider did not have
   `IsMoveToPointEnabled` and had the same RepeatButton commands. Resolution:
   enabled move-to-point, removed the commands and added an explicit click
   position handler.
4. **Video click hook overlapping the HUD.** The low-level mouse hook used only
   a screen-rect check. Resolution: it now validates that the clicked HWND's
   top-level root is the owning MainWindow; HUD/top-toolbar Popup HWNDs are
   ignored even when their screen rectangle overlaps the video.
5. **Seeking auto-hide.** The HUD timer could close during a drag. Resolution:
   `_isUserSeeking` and mouse capture suspend auto-hide until release/lost focus.

The HUD remains a separate owned, non-topmost Popup above the libmpv HwndHost.
That is required by WPF airspace; it is not a transparent in-window overlay and
never receives clicks through to the video.

## Fullscreen auto-hide only

Windowed mode keeps the bar as a persistent docked WPF bar. It does not
auto-hide, so buttons and the timeline are always reachable.

In fullscreen the docked row is collapsed and the bar is an owned Popup that is
closed by default. Mouse movement over the video or **Tab** reveals it; it
auto-hides after the normal HUD timeout. This keeps the fullscreen video
edge-to-edge until the user asks for controls.

## Seamless fullscreen switch

The fullscreen transition no longer replaces `WindowChrome`, toggles
`ResizeMode`, or sends `SWP_FRAMECHANGED`. It only changes topmost state and the
monitor bounds, then restores the previous bounds on exit. The libmpv context and
media are never reinitialized, avoiding the black frames seen during DWM/chrome
recalculation.

## Fullscreen overlay range

Fullscreen has a separate HUD instance inside a Popup. It starts closed, opens
when the pointer enters the bottom 120 px range or the HUD itself, and closes
when the pointer leaves that range. The video is not resized by this behavior.
Windowed mode uses a persistent docked HUD instance and never auto-hides.

## Transient engine state

During a fullscreen host rebind the player keeps `IsEngineAvailable` true and
suppresses `ShowNoEngine` and engine-error toasts. A real initialization failure
still clears availability and displays the error after the transition.

## Windowed vs fullscreen placement

In windowed mode the same `HudRoot` is reparented into a third row below
`VideoArea` (`DockedHudHost`), so it is a normal, reliable WPF bottom bar rather
than a Popup over the native video. The video area shrinks by the bar height, so
subtitles can never be hidden by it.

Entering fullscreen moves `HudRoot` back into the owned Popup, collapses the
docked row and hides the top toolbar. The Popup is closed by default, so the
video is edge-to-edge. Mouse movement or **Tab** opens the bottom overlay; the
top edge reveals the top toolbar. Exiting fullscreen closes and re-docks the bar.

## Subtitle clearance

When the bottom HUD opens, `PlayerViewModel.SetHudVisible(true)` raises
libmpv `sub-pos` from the preferred value to `min(preferred, 82)` over a 180 ms
smoothstep animation. When the HUD auto-hides or closes, it animates back to the
exact preferred value. `PlayerSubtitlePosition` (0–100, default 100) in
`settings.json` is never overwritten, and `sub-delay` is untouched.

## Runtime checks

1. Open a video from the player.
2. Confirm the sidebar is gone and the video starts at the window's left edge.
3. Hover the video: HUD appears; move away and wait three seconds: HUD hides.
4. Click each transport button and verify state/time changes.
5. Click the timeline at 25%, 50% and 75%; playback jumps to that point.
6. Drag the slider thumb; HUD must not auto-hide during the drag.
7. Change speed, audio delay, subtitle delay, volume, A, B and A–B.
8. Open MediaInfo, then Playlist, then close each.
9. Enter fullscreen via the toolbar button, double-click and Alt+Enter.
10. Confirm the video area is exactly monitor-sized (`0,0` to full width/height)
    and no left/top strip remains.
11. Move the pointer to the top edge: the compact toolbar appears; move down:
    it disappears. The bottom HUD behaves independently.
12. Alt-tab to another app: HUD/top toolbar disappear. Restore Mobdea: they
    remain hidden until the next pointer interaction.
13. Minimize and restore: no stale HUD is visible.
14. Press `Esc` to exit fullscreen; the sidebar remains hidden in player mode
    and the Back button returns to the dashboard.
