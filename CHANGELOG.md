# Changelog

## 2.3.0

- **See what slows down your PC.** The stats panel now lists the apps using the most CPU and memory.
  It remembers them along with the graphs, so point at a spike to see which app caused it.
- **How long your batteries last.** The panel lists your mouse and Bluetooth devices with their time
  left, and so does the low battery warning. NxtHUD learns it from how fast each one really drains, so
  it says nothing until it has seen a few drops. What it learns stays on your PC.
- **Shortcuts for the stats panel and the volume mixer.** They are in Settings → Flyouts, next to the
  other two.
- **Save your settings to a file.** Load it again after reinstalling Windows, or on another PC. It is
  in Settings → General.
- **Fixed: the GPU and disk figures no longer start with a false 0.**

## 2.2.0

- **Graphs of your PC's stats.** Click the stats on the taskbar to see the last 3 minutes of CPU,
  memory, GPU, network and disk, for the figures you have switched on. Point at a graph to read the
  values from that moment. Click anywhere else to close it. Task Manager is now a button in there.
- **Scroll to change the volume.** Turn the mouse wheel over the now-playing widget. You can switch
  that off in Settings → Taskbar.
- **A shortcut for your speakers and headphones.** Pick one in Settings → Flyouts, and it jumps to the
  next device in any app or game. A small flyout says which one is on. Devices you never use, such as
  a monitor without speakers, can be left out.
- **Shortcuts that are already taken say so.** Before, nothing happened when another app had the keys.
- **Fixed: a Bluetooth device could show its old battery level for up to a minute after connecting.**
  Windows remembers the level from last time and gives that out first. NxtHUD now waits for the device
  to report, so charged headphones no longer show up as nearly empty or set off a low battery warning.

## 2.1.0

- **The taskbar panels work on every display.** Put the now-playing widget and the stats on the main
  display's taskbar, on the other displays', or on all of them. Each has its own setting in
  Settings → Taskbar. A click on the widget opens the media flyout on that display.
- **A fullscreen app only hides the panels on its own display.** The stats stay on the second screen
  while you play on the first.
- **Mute your microphone anywhere.** Pick a shortcut in Settings → Flyouts, such as Ctrl+Alt+K, and it
  works in every app and game. A small flyout says whether the microphone is on, and the tray menu has
  it too. If you like, a red icon stays on the taskbar while it is muted; click it to unmute.
- **Pick your microphone in the volume mixer.** It sits below the output device, with a mute button.
- **Fixed: a slow audio device could freeze NxtHUD.** The volume keys and the volume bar no longer
  wait for Windows. If a device takes longer than a second, Windows gets the volume keys back until
  it answers.

## 2.0.0

- **Volume mixer.** The arrow in the volume flyout opens a list of every app with sound, each with
  its own level and mute button. It opens the way you left it, and *Volume mixer* in the tray menu
  gets you there without a volume key.
- **Switch between speakers and headphones.** The top of the mixer shows where sound goes. Click it to
  pick another device. Calls follow along, unless you gave them a device of their own in Windows.
- **Drag the volume bar.** Click or drag it, or turn the mouse wheel over it. Click the speaker to
  mute.
- **Tidier settings.** The long Flyouts page is now three: *Flyouts*, *Taskbar* and *Battery*. Where
  flyouts appear has moved there from *Appearance*. All your settings stay as they are.
- **Fixed: a flyout closed itself after a click.** With the media flyout switched off but opened from
  the taskbar widget, picking a player closed it.

## 1.10.1

- **Fixed: the taskbar panels lost their right and bottom part.** When another program minimized
  them, as Claude does while it controls the computer, they stayed that way until NxtHUD was
  restarted. They now go straight back to normal.
- **Fixed: the taskbar panels and flyouts disappeared while a see-through overlay covered the
  screen**, such as the border Claude draws while it controls the computer. NxtHUD took it for a
  fullscreen app. Real fullscreen games and videos still hide them.

## 1.10.0

- **Seek in the media flyout.** Click the progress bar to jump, or drag along it and let go where
  you want to be. Works with players that allow it.
- **Shuffle and repeat.** Both are next to the progress bar for players that support them. Repeat
  goes from off to everything to the one track. Websites can't offer either one, in any browser.
- **Pick which player to follow.** With several players open, such as Spotify and a browser, the
  media flyout lists them. The flyout, the taskbar widget and your keyboard's media keys then stay
  with the one you pick. *Auto* follows whichever Windows considers current, as before.
- **Pick a line for every figure.** CPU, memory, GPU, network, disk and each battery can now go on
  line 1 or line 2 of the taskbar stats, or be off. One list in Settings → Flyouts replaces the
  checkboxes and the separate battery choices. Your current layout stays as it is.
- **Update from inside the app.** *Update now* in Settings → About, or *Update to NxtHUD x* in the
  tray menu, downloads the new version, checks it against its published checksum, installs it and
  starts NxtHUD again. The portable version still opens the download page. This works for updates
  after 1.10.0.
- **Fixed: the stats panel vanished when the taskbar was short of space.** It was meant to leave out
  the less important figures first, but disappeared altogether. Each line now drops only what does
  not fit on it.
- A single Bluetooth device can be left off the taskbar and still warn when it runs low.
- Song details are read again when a player that has only just opened is not ready to give them.
- Player names keep their own spelling: ytm-rs is no longer shown as Ytm-rs.

## 1.8.2

- **The installer closes NxtHUD for you.** Upgrading asked you to exit NxtHUD first, and a silent
  upgrade (winget or a script) gave up while it was running. Setup now closes the running copy
  itself; a silent one starts it again afterwards.

## 1.8.1

- **A switched-off mouse leaves the taskbar right away.** Its battery now goes within about 10
  seconds instead of 10 minutes, and is back a few seconds after you switch it on. A mouse that
  falls asleep looks the same to its receiver, so it leaves too until you move it.
- **Low battery warnings survive a game.** A warning that came up during a fullscreen game was
  never shown at all. It now appears once the game ends. Several devices running low together are
  all named instead of only the last one.
- **Recovers when Windows' graphics fail.** If drawing keeps failing, NxtHUD restarts itself
  instead of sitting in the tray broken, and no longer floods its log.
- **Update checks that fail are retried.** The first check often ran before the network was up
  after signing in, and the next came a day later. It now tries again after a few minutes.
- **The volume keys come back to NxtHUD.** With no playback device at sign-in, or after one
  failure, the Windows volume overlay returned until a restart. NxtHUD now takes over again once
  the volume can be changed.
- **Settings are safe when their file is locked.** If another program had the settings file open
  at start-up, defaults could be saved over it. NxtHUD now waits for the file and never replaces
  one it could not read.
- **Holding the mute key** mutes once instead of flipping on and off.
- **Song position after a pause** no longer jumps ahead with players that don't report it.
- **A flyout closed under the pointer** no longer leaves the next one stuck on screen.
- **The visualizer rests** while a fullscreen app covers the taskbar or there is no room for it.
- Fixed a rare timing slip that could stall the battery reading of ATK mice.

## 1.8.0

- **Charging bolt for ATK mice.** While an ATK mouse charges, its level shows a lightning bolt,
  and the low battery warning waits until it is unplugged. An ATK mouse on its cable is now read
  through the cable instead of dropping off the taskbar. (AJAZZ / Yichip receivers don't report
  charging, so those mice get no bolt.)
- **A switched-off mouse leaves the taskbar.** AJAZZ and ATK receivers keep answering with the
  last level after the mouse is switched off. NxtHUD now notices when the mouse is away and hides
  its level after 10 minutes, so short pauses no longer make it flicker and a mouse that is off
  no longer stays forever. Moving it brings the level back.
- **Mouse icon.** The receiver's mouse now shows as a mouse icon and its level, like a Bluetooth
  mouse, instead of the word "Mouse".
- **Mouse battery every 20 seconds** instead of every minute, so charging and waking show sooner.
- **No more stale Bluetooth headphones.** After standby Windows could keep switched-off headphones
  on its connected list for hours; NxtHUD now checks that the device is really there. Headphones
  that Windows keeps listing also leave the taskbar within seconds of switching off.

## 1.7.2

- **A line for each battery.** When Bluetooth devices are connected, the taskbar stats settings
  list the mouse and each device with its own *Line 1 / Line 2* choice, so you can keep the mouse
  on top and your headphones at the bottom, or any mix. *Batteries on* still moves them all at
  once.
- **Bluetooth devices come and go right away.** A device now leaves the taskbar about a second
  after it disconnects (and shows up as fast when it connects), instead of up to a minute later.
- **No more stale mouse level from the receiver.** Mice with both a 2.4 GHz receiver and
  Bluetooth keep the receiver answering with the last level after switching to Bluetooth; the
  receiver's figure is now hidden while a Bluetooth mouse is connected, which already shows it.

## 1.7.1

- **Bluetooth batteries as icons.** On the taskbar each Bluetooth device now shows as an icon for
  its kind (headphones, speaker, mouse, keyboard, gamepad, phone) and its level, so long names
  like "soundcore R60i NC" no longer crowd the panel out. Two of a kind get a number; hover the
  panel for the full names.
- **Batteries on line 1 or 2.** A new *Batteries on* choice under the taskbar stats puts the mouse
  and Bluetooth batteries with the CPU figures or with network and disk.
- **The stats panel no longer disappears when space is short.** It drops the second line, then
  the least important figures one at a time (GPU temperature first, CPU last), and only hides
  when not even one figure fits.

## 1.7.0

- **Bluetooth batteries.** NxtHUD now shows the battery of every connected Bluetooth device that
  reports one (headphones, earbuds, mice, keyboards...), as Windows sees it. Tick *Bluetooth
  batteries* under the taskbar stats to show each one there, such as "soundcore R60… 80%".
- **Low battery warning for Bluetooth devices.** A new *Bluetooth batteries* card in Settings →
  Flyouts warns once when a connected device drops below the level you pick, naming the device.
  It lists the devices connected right now; untick one to leave it out of the warning and the
  taskbar stats.
- The low battery flyout is a little wider, to fit device names.

## 1.6.1

- **Razer mice (experimental).** The mouse battery now also reads Razer wireless mice, through
  their dongle or dock. It is new and only lightly tested; if your Razer shows nothing, please
  open an issue with your log file (`%AppData%\NxtHUD\logs\nxthud.log`).
- *Mouse for battery* in Settings → Flyouts gains a Razer choice.

## 1.6.0

- **ATK mice.** The mouse battery now also works with ATK mice and dongles on ATK's BitMouse
  protocol, such as the ATK Zero, wireless or on the cable.
- **Choose your mouse.** A new *Mouse for battery* setting under Settings → Flyouts picks which
  mouse the battery comes from: Automatic (the first supported one found), AJAZZ / Attack Shark
  (Yichip) or ATK. Handy when two mice are plugged in.
- The log now lists what NxtHUD found the first time it looks at an ATK mouse, to help with
  models that do not answer yet.

## 1.5.0

- **Wireless mouse battery.** NxtHUD can now show the battery of a gaming mouse on a Yichip
  2.4 GHz receiver (USB ID 3151:402D), such as the AJAZZ AJ159 and the Attack Shark R2, which
  Windows itself cannot see. Tick *Mouse battery* under Settings → Flyouts → Taskbar stats to
  add "Mouse 76%" to the panel.
- **Low mouse battery warning.** A flyout warns once when the mouse drops below the level you
  pick (20% by default, 5 to 50%), and again only after it has been charged. It appears where
  the lock keys flyout does. Switch it off under Settings → Flyouts.
- NxtHUD only sends the mouse the same read-only status request its maker's software uses,
  about once a minute, so both can run side by side.

## 1.4.9

- **Fixed: the Up Next card turning solid black.** Up Next pops up by itself when a song changes,
  so it was sometimes first opened while the screen was off, and a window made then could never
  show Mica or Acrylic again. NxtHUD reuses its flyout windows, so it stayed black for every song
  until NxtHUD restarted. Now the flyouts are rebuilt whenever the screen comes back on or the
  displays change.

## 1.4.8

- **Fixed: the visualizer froze after sleep.** After waking, the music played but the bars stayed
  still until you paused and played again. Windows kept NxtHUD's audio listener open but stopped
  sending it sound. NxtHUD now reopens it after waking, when the default speakers or headphones
  change, and whenever it hears nothing for a few seconds while music is playing.

## 1.4.7

- **Fixed: the taskbar widget and stats vanished when you opened Start.** Opening the Start menu
  knocks them loose from the taskbar, and 1.4.6 replaced them with new windows, so they
  disappeared until things settled. They stay on screen and clickable when that happens, so
  NxtHUD now keeps them and only replaces a window that is really gone.

## 1.4.6

- **Fixed: song covers sometimes missing.** Some players, Spotify among them, announce a new
  song before its cover is ready. NxtHUD now asks for the cover again a few times while the song
  plays, so it appears as soon as the player has it instead of staying on the player's icon.
- **Fixed: the taskbar widget and stats could get stuck.** If one of them is destroyed behind
  NxtHUD's back or keeps coming loose from the taskbar, NxtHUD now replaces it with a fresh
  window instead of trying to reattach it over and over (and filling the log).

## 1.4.5

- **Smoother Vietnamese.** The Vietnamese translation now reads the way people actually talk
  about their PC, keeping everyday tech words in English: taskbar, widget, log, RAM, VRAM,
  driver and Task Manager.

## 1.4.4

- **NxtHUD now speaks Vietnamese.** Pick *Tiếng Việt* under Settings → General → Language, or
  leave it on "Use system language" and NxtHUD switches by itself when Windows is in Vietnamese.
  The settings window, flyouts, tray menu and update notices are all translated.
- The README is also available in Vietnamese and Simplified Chinese.

## 1.4.3

- **Fixed: the music widget on the taskbar stopped reacting to clicks.** It stays above the
  taskbar only while Windows keeps it attached to the taskbar, and something (seen after
  monitor changes) could detach it, leaving the taskbar on top of it. The widget and the stats
  panel now check every 1.5 seconds and reattach themselves, noting it in the log.

## 1.4.2

- **Fixed, the real cause this time: the taskbar stats panel turning into a gray box.** Whenever
  Windows announced a colour or theme change (energy saver switching transparency off, the
  settings Windows applies a minute or two after sign-in, waking from sleep), NxtHUD's theme
  refresh gave the stats panel a themed background, because WPF had picked the panel as the
  app's "main window". The panel and the music widget now never take that role, like the
  flyouts and the settings window already didn't.

## 1.4.1

- **Lighter on games:** while a fullscreen game or app covers the taskbar, NxtHUD no longer
  re-reads the taskbar's buttons every 1.5 seconds. The widget and stats are hidden then anyway;
  they pick up where they left off when you leave the game.
- **Waking from a dimmed screen** now counts as waking too: some PCs go from dimmed straight
  back to on, and NxtHUD missed that when deciding to refresh the taskbar windows.
- **Update check:** a four-part version such as 1.4.0.1 is now recognised as newer than 1.4.0.

## 1.4.0

- **Update notices.** NxtHUD now checks GitHub for a newer release 30 seconds after it starts
  and once a day. When one is out it tells you once with a notification, and adds a
  "Download NxtHUD x" item to the tray menu; both open the release page. Settings → About has
  a new card to switch this off, check now, or download. Nothing about you is sent.
- **Fixed for good: the taskbar stats panel and music widget turning gray.** 1.3.1 rebuilt them
  after waking from sleep, but they could also go gray right after starting Windows. They are
  now drawn by the processor instead of the graphics card, so a graphics reset (sign-in, sleep,
  driver updates, switching graphics chips) can no longer wipe their see-through background.
- **Fixed: start-with-Windows jumping to another copy.** Running a second copy of NxtHUD (the
  portable zip, or a build) used to re-point start-with-Windows at that copy. Now it only moves
  the entry when the registered copy no longer exists, for example after you moved the folder.

## 1.3.1

- **Fixed: the taskbar stats panel (and the music widget) turning into a gray box** after the
  PC woke from sleep. Waking resets the graphics, and the see-through windows lost their
  transparency until you toggled them. NxtHUD now rebuilds them on its own a couple of seconds
  after the screen comes back on, and after display changes.

## 1.3.0

- **NxtFlyout is now NxtHUD.** Same app, new name: the installer, the exe, the Start menu
  entry, the tray and the settings window all say NxtHUD. The project moves to
  github.com/exa1t/NxtHUD (the old address redirects).
- **Upgrading from NxtFlyout** just works: run the NxtHUD installer over it. It keeps your
  install folder, removes NxtFlyout's old program files and shortcuts, and closes a running
  NxtFlyout first. On its first start NxtHUD copies your settings (and logs) from
  `%AppData%\NxtFlyout` to `%AppData%\NxtHUD` and moves start-with-Windows to the new name,
  keeping it off if you had switched it off in Task Manager. The old folder is left in place.

## 1.2.0

- **Taskbar stats.** Optional CPU, memory, GPU, network and disk figures in the free space next
  to the notification icons, with GPU memory and GPU temperature as extras. Each figure can be
  switched on or off, the refresh pace is adjustable, and a click opens Task Manager. Off by
  default: turn it on in Settings → Flyouts → Taskbar stats.

## 1.1.2

- **Volume keys work while music plays.** With the taskbar visualizer running, the volume keys
  failed and were handed back to Windows, so the Windows volume overlay appeared instead of
  NxtFlyout's flyout. Fixed.
- **Taskbar widget stays clear of the taskbar's icons.** It now finds where the Start button,
  app icons, Widgets button and tray are, and only uses the free space between them. When space
  runs short it narrows the title, then hides the visualizer, then the text, and hides itself if
  even the cover and buttons do not fit. With left-aligned icons it moves after the last icon.

## 1.1.1

- NxtFlyout is now MIT-licensed (`LICENSE`). The installer and portable zip include `LICENSE.txt`
  and `THIRD-PARTY-NOTICES.txt` with the licences of the bundled libraries.

## 1.1.0

- **One-click install.** Every release now ships `NxtFlyout-Setup-<version>.exe`, built
  automatically on GitHub. It bundles everything it needs (no .NET install), needs no
  administrator rights, and can start NxtFlyout at sign-in.
- Shorter setup wizard: options, install, done. Optional desktop shortcut.
- Upgrades close the running copy and keep settings; a silent upgrade restarts the app.
- Portable zip and SHA-256 checksums alongside the installer.
- Faster start-up: the app is precompiled (ReadyToRun).
- CI builds and tests every push to `main`.

## 1.0.0

- Media, volume, lock keys and Up Next flyouts; taskbar widget and visualizer; Fluent settings
  window; Mica/Acrylic; multi-monitor and DPI support; English localization.
