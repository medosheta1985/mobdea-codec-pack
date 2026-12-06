# Playback history and multiple player windows

## Runtime state

- History file: `%LOCALAPPDATA%\MobdeaCodecPack\playback_history.json`
- Key: normalized absolute path (or absolute HTTP/HTTPS URL)
- Value: `PositionSeconds`, `DurationSeconds`, `LastPlayedUtc`
- Writes are serialized, merged and atomically replaced via a same-folder
  temporary file + `File.Move(..., overwrite: true)`.

## Quick test — resume

1. Play a video longer than 20 seconds.
2. Wait until roughly the middle, then close the player window.
3. Open `playback_history.json`: the file should contain its timestamp.
4. Reopen the same file (or launch `Mobdea.exe --open "<file>"`).
5. The player should resume near the saved timestamp, not `00:00`.
6. Drag/click the timeline after loading; the save should follow the new
   position and must not be overwritten by the old history seek.
7. Seek into the final ten seconds and close. The entry should be removed and
   the next open should start from `00:00`.

## Quick test — multiple windows

1. Start a video in the main player.
2. Click **New player window** in the player toolbar (or the fullscreen top
   toolbar). A second independent player window appears.
3. Open a different video in each window. Both have independent libmpv engines,
   HUDs, fullscreen state, playlists and volume.
4. In one window click **Mute other player windows**; the other window becomes
   silent, and toggling it off restores the previous volume.
5. Close one window. The other window and its playback stay alive.
6. Close the last player window. The process exits.
7. With two windows playing, close both; both entries should be present in
   `playback_history.json` (no lost update).

## Notes

- The history service is shared by all windows but uses a static per-file
  semaphore and read-merge-write, so simultaneous saves do not clobber each
  other.
- Each `ShellViewModel` owns its own `PlayerViewModel` and each
  `PlayerViewModel` owns its own `MpvPlaybackEngine`; there is no static player
  instance.
