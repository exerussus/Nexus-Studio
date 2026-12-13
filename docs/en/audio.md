# Sound (audio module)

Sound is a module: an app that does not take it has no sound code, and its core is built without SDL's audio. An
app takes it with `-p:NxAudio=true`, which links the module (`src/AppCore.Audio`) and the core's audio variant
(`build/native/<rid>-audio`, see [building.md](building.md)).

## The catalog

`Assets/App/sounds.json` lists the app's sound events. The fields follow AppCore's SoundSettings.

```json
{
  "enabled": true, "masterVolume": 1, "voices": 16, "closeAfter": 2, "clipsRoot": "Assets/AppSounds",
  "ui": { "click": "ui.tap", "popupOpened": "ui.open", "popupClosed": "ui.close", "error": "ui.error" },
  "sounds": [
    { "key": "ui.tap", "isDefault": true, "volume": 0.7, "pitchMin": 0.95, "pitchMax": 1.05, "cooldown": 0.05,
      "clips": [ { "clip": "Ui/tap.wav", "volume": 1 } ] },
    { "key": "ui.select", "mode": "default" },
    { "key": "game.bonus", "clips": [ "Ui/success.ogg" ] }
  ]
}
```

| Field | What |
| --- | --- |
| `enabled` | off: nothing is loaded, every play returns at once |
| `masterVolume` | 0..1, over everything |
| `voices` | sounds at once (1..64); when all play, the oldest gives way |
| `closeAfter` | seconds of silence after which the output device closes (0: never) |
| `clipsRoot` | folder of the clips, a project path |
| `ui` | the events the views' actions play: `click`, `popupOpened`, `popupClosed`, `pageShown`, `error`, `critical` |
| `sounds[]` | the events, in order: the place of an event is its number |

An event: `key` (letters, digits, `.`, `_`, `-`), `title`, `when` (notes for whoever fills the catalog),
`isDefault`, `mode` (`custom`: its own clips, `default`: the clips of `defaultKey` or of the entry marked
`isDefault`, `off`), `volume`, `pitchMin`/`pitchMax` (the pitch varies within them at every play), `cooldown`
(seconds after a play during which the event stays silent: a burst of clicks is one sound), `bus` (`ui`; `world`
is the place for 3D), `clips` (a file name, or `{ "clip", "volume" }` to even out variants).

Clips are WAV (any format SDL reads) or OGG Vorbis. They are decoded once, at start, into float stereo 48 kHz:
the demo's 5 clips take 391 KB decoded and 18 ms to load on a mid-range phone.

`nexus-ui gen` (the views' generator) writes a `Sounds` class with a constant per event: `Sounds.GameBonus` for
`game.bonus`. Problems of the catalog are warnings: what is wrong stays silent, the rest plays.

## Playing

```csharp
AppAudio.Start(SoundCatalog.Parse(json), path => AppFiles.Read(dir, path));   // once, before the loop
AppAudio.Play(Sounds.GameBonus);                 // by number: no strings, no allocations
SoundHandle hit = AppAudio.Get("game.hit");      // by key, taken once
hit.Play(0.5f);
// in OnUpdate:
AppAudio.Update(); wake = Math.Min(wake, AppAudio.NextWake);
AppAudio.Stop();                                 // after the loop
```

`Play` allocates nothing: the catalog is baked into flat arrays at start. Variants of an event never repeat back to
back; the random numbers come from a xorshift of the module's own. `Muted`, `MasterVolume` and `StopAll` are the
user's settings; `Problems` lists what did not load.

The views' actions play without code: the module reads the core's events (`UiClick`, `AppViewEvent`) in `Update`
and plays what `ui` names. The views know nothing of sound.

## Silence costs nothing

An open output device keeps SDL's audio thread busy: 6 % of a core on a mid-range phone, even in silence. So the
device opens with the first sound and closes `closeAfter` seconds after the last one ends; `NextWake` brings the
app's loop back for it. With the device closed the app idles at 0 %.

Opening takes 20–60 ms on Android, so it runs on a thread of its own: the sound is queued at once and starts when
the device is there; the frame that asked for it is not held up. The first sound after a silence comes that much
later.

## Mixing

There is no mixer of our own: SDL mixes every audio stream bound to the device. A voice is a stream; playing a clip
clears it, queues the clip's samples without a copy, and sets the gain and the speed (the pitch). Native API:
`native/include/nx_audio.h`.

## Commands

With the game bridge, `AudioCommands.Register(GameBridge.Commands)` adds:

| Command | What |
| --- | --- |
| `audio.state` | on, muted, device open or closed (how many times it opened and how long the last opening took), voices, clips, plays, cooldowns, problems |
| `audio.list` | the events: key, mode, clips |
| `audio.play <key> [--volume]` | plays an event as the app does (cooldown, variants, pitch) |
| `audio.mute [on\|off]` | mutes |
| `audio.keep on\|off` | keeps the device open through silence (measurements) |

The host's `app.cpu <package>` measures what an app costs while it runs.
