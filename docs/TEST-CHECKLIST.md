# Test checklist

Copy this list into an issue or a note and tick items off. For every failure, attach the log
(tray → *Open log file*).

Test setup: PC name, Bluetooth adapter and driver version, iPhone model and iOS version.

## 1. Discovery and pairing
- [ ] With *Settings → Bluetooth & devices* open on the PC, the iPhone finds the PC under the expected name (e.g. `My-Pc`).
- [ ] Pairing shows the same 6-digit code on both screens.
- [ ] After pairing, the tray menu lists the iPhone as "(paired, not allowed)".
- [ ] *Allow and connect* → icon turns green, "Connected" notification appears, audio plays.
- [ ] A second paired device (another phone or tablet) that is **not** allowed cannot play to the PC.
- [ ] *Stop allowing this device* → playback stops and the iPhone can no longer pick the PC.

## 2. Connecting from either side
- [ ] PC side: tray → iPhone → *Connect* starts the stream.
- [ ] iPhone side: Control Center → audio output → pick the PC (icon blue beforehand) starts the stream.
- [ ] PC side *Disconnect* → audio returns to the iPhone speaker. Within ~2 s the icon is blue again.
- [ ] iPhone side disconnect (pick "iPhone" as output) → icon goes blue. With *Reconnect if the connection drops* off, the PC does **not** grab it back.

## 3. Latency
Method: on the iPhone open an app that plays a sound the instant you tap (a drum-pad or metronome
app with sound on tap). Record with a second phone's voice memo app, held between the iPhone and the
PC speaker, while you tap the iPhone screen hard 10 times. Open the recording in Audacity: delay = the
gap between the tap click (finger on glass) and the sound from the PC. Subtract ~20 ms for the app's
own delay.
- [ ] Median delay: ____ ms (expected 100–250 ms)
- [ ] YouTube video: lips and voice look in sync.
- [ ] A game: delay is acceptable for you: ____

## 4. Dropouts and range
- [ ] 30 minutes of continuous music at 1–3 m: number of dropouts ____ (target 0).
- [ ] Walk away until it breaks up. Note the distance ____ m. Come back: does audio resume by itself?
- [ ] Heavy Wi-Fi traffic on the PC (large download) during playback: dropouts? ____
- [ ] CPU load (e.g. a game or video export) during playback: dropouts? ____

## 5. Output device switching and volume
- [ ] Tray → *Output device* lists all active outputs and ticks the current default.
- [ ] Switch speakers → headphones while playing: audio moves within ~2 s (with *Reconnect after switching* on).
- [ ] Same test with *Reconnect after switching* off: does audio still follow? ____ (this decides the default)
- [ ] Unplug the headphones while playing: audio continues on the next default device (or note what happens).
- [ ] The tray volume slider and *Mute* change the PC volume.
- [ ] iPhone volume buttons change the PC volume: yes / no ____

## 6. Sleep / wake and restarts
- [ ] Sleep the PC while streaming. Wake it: within ~10 s the icon is blue or green and *Connect* works (auto-connects if that setting is on).
- [ ] iPhone Bluetooth off, then on: the icon goes blue, *Connect* works.
- [ ] PC Bluetooth off (Quick Settings): the icon turns red with "Bluetooth is off". Turn it on: within ~15 s the icon returns to blue.
- [ ] Exit the app while streaming: audio returns to the iPhone. Start the app again: it auto-connects.
- [ ] *Start with Windows* on → reboot → the app is in the tray and auto-connects.
- [ ] Starting the app a second time shows "already running" instead of a second icon.

## 7. "Wi-Fi roaming"
Bluetooth doesn't use Wi-Fi, so roaming between access points should have no effect. Confirm:
- [ ] Switch the PC or the iPhone to another Wi-Fi network or turn Wi-Fi off during playback: no interruption.

## 8. Install and uninstall
- [ ] The installer runs without an admin prompt and starts the app at the end.
- [ ] The uninstaller stops the app and removes the start-with-Windows entry.
- [ ] Reinstall: the allowed iPhone is remembered (settings in `%APPDATA%\BtAudioReceiver`).
