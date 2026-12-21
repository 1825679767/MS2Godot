# Headphone spatial audio (engine patch 0039)

The Sound tab option "Headphone spatial audio" (off by default) adds two direction cues to positional sounds on
headphones: the far ear hears a sound a little later and a little duller than the near ear. Our engine build does
this (`engine/patches/0039-AudioStreamPlayer3D-optional-headphone-spatial-cues.patch`). The option sets the engine's
project setting `audio/general/headphone_spatial_audio` while the game runs (`SoundBuses.ApplySpatialAudio`).

The patch also adds the engine feature tag `headphone_spatial_audio` (`OS.HasFeature`). On an engine without it (stock
Godot, or one of our builds from before the patch) the game does not set the key, and the option row is locked with the
note "Needs the game's own engine build.".

## The model

The model is a sphere head of radius a = 8.75 cm, with sound at c = 343 m/s. It has no pinna, so sounds ahead and
behind give the same cues.

- **Direction:** the source position in the listener's frame (x right, z back) gives the lateral angle
  φ = asin(|x| / |p|). It is 0 straight ahead or behind and 90° at the side. Height only shrinks φ.
- **Interaural delay (Woodworth):** τ = a / c · (φ + sin φ). It reaches 656 µs at the side. The far ear is delayed
  by τ and the near ear by 0.
- **Head shadow (Brown and Duda):** a one-pole shelf H(s) = (2ω0 + α s) / (2ω0 + s), with ω0 = c / a, made digital
  with the bilinear transform. α(θ) = (1 + αmin/2) + (1 − αmin/2) · cos(θ / 150° · π) with αmin = 0.1. θ is the
  angle between the ear's axis and the source.
  - The far ear (θ = 90° + φ) gets the shelf normalised to α(90°), so it is flat at φ = 0.
  - The near ear stays flat: the game's panning already makes the near side louder.
- **Strength:** both cues scale with the player's `panning_strength` (capped at 1). Sounds the client plays without
  a position (FMOD pan level 0) get none. With the global `audio/general/3d_panning_strength` at 0, there are no
  cues either.
- **Output:** stereo output only. On surround speaker modes the setting does nothing, and the option row is locked with
  the note "Works with stereo output (headphones).".

## Where it runs

`AudioStreamPlayer3D` works out the cues with its panning, on the physics frame, for the first listener in range. The
four values (delay and shelf for each ear) are packed as 16-bit fixed-point numbers (the delay in 0.1 µs steps) into
one 64-bit value, so the mixer always reads both ears and both cues from the same update. A new playback gets them in its `start_playback_stream` call. After that
the player sends them with `AudioServer::set_playback_spatial_params` only when they change. Both calls are C++ only
(no binding, so the C# glue is unchanged).

In `_mix_step`, after a playback has mixed its block and before the bus sends, the server applies the cues:

- Each ear has a 256-frame delay ring with a fractional (linear) read.
- The shelf is a first-order filter.
- Delay and shelf ramp linearly over the block, from the previous block's values to the new ones. The delay changes
  by at most 2% of a frame per frame, so a turning camera or a moving source does not click.

A new playback has its cues in full from its first mixed block: the far ear's ring is still silent, so the jump to the
full delay only delays the far ear's onset, with no click. Short sounds such as footsteps and hits carry their
direction in their first milliseconds, so they need the cue from the start. When the setting is switched during a
sound, the cues ramp in from flat (the ring is seeded with the block's first sample) or ramp out to flat.

When a voice is flat (the setting is off, or the source is straight ahead) and its ramp has ended, the server does
not touch it. The output is then the same, bit for bit, as an engine without the patch.

Accepted limits:

- Every playback node carries the two 256-frame rings, about 2 KB, also for 2D, UI and music playbacks. At the game's
  voice counts that is a few hundred KB at most, so the rings are not allocated lazily.
- When a stream ends by itself, the far ear's last frames still in the ring (at most 31 at 48 kHz) are not played.
  The end of a sound is usually a fade to silence, so nothing audible is lost.

## Checks

The checks are offline renders: Movie Maker mode with `--fixed-fps 60`, the Dummy audio driver, 48 kHz and 32-bit
PCM. The base engine is the same source and compiler without the patch.

- **Off:** 32 orbiting voices (four panning strengths, inverse-distance rolloff, 10 s) and a 360° sweep (18 s) are
  byte-identical to the base engine, and so is the onset scene below.
- **On:** one noise source at 2 m, in 5° steps (0 = ahead, 90 = right). The measured delay is the cross-correlation
  peak, and it stays within 12 µs of the model on all 72 steps. ILD is the level of R − L in dB: the engine's own
  panning (off) and with the cues (on), over the whole band and above 4 kHz.

| angle | model delay µs | measured µs | ILD off | ILD on | >4 kHz off | >4 kHz on |
|---|---|---|---|---|---|---|
| 0 | 0 | 0 | 0.0 | 0.0 | 0.0 | 0.0 |
| 15 | 133 | 130 | 1.4 | 7.0 | 1.4 | 8.4 |
| 30 | 261 | 266 | 2.7 | 11.5 | 2.7 | 14.6 |
| 45 | 381 | 382 | 3.9 | 14.1 | 3.9 | 19.4 |
| 60 | 488 | 500 | 5.0 | 15.7 | 5.0 | 22.6 |
| 75 | 580 | 586 | 5.7 | 15.8 | 5.7 | 20.1 |
| 90 | 656 | 659 | 6.0 | 14.8 | 6.0 | 18.0 |
| 120 | 488 | 500 | 5.0 | 16.1 | 5.0 | 22.8 |
| 150 | 261 | 266 | 2.7 | 11.5 | 2.7 | 14.6 |
| 180 | 0 | 0 | 0.0 | 0.0 | 0.0 | 0.0 |
| 270 | −656 | −659 | −6.0 | −14.9 | −6.0 | −17.9 |

The left side mirrors the right within 0.4 dB.

- **Onset:** a 0.2 s noise burst every 0.5 s, each a new playback, at 90°, 45°, 30° and 270° in turn. The delay is
  measured in windows after each burst's first sample. The cue is in full from the first window:

| angle | model µs | 0-5 ms | 5-10.7 ms | 10.7-21.3 ms | 21.3-32 ms | 32-60 ms |
|---|---|---|---|---|---|---|
| 90 | 656 | 658 | 659 | 659 | 660 | 659 |
| 45 | 381 | 379 | 381 | 381 | 383 | 382 |
| 30 | 261 | 265 | 265 | 266 | 266 | 266 |
| 270 | −656 | −658 | −659 | −659 | −660 | −659 |

- **Switching:** switched on 4 s into the 32-voice render, the output is the same as with the setting off up to the
  switch, and the change then grows from 0 over the first block. Switched off, it is the same as off again from 0.2 s
  after the switch.

## Cost

The cost was timed on the audio thread with a temporary timing build: the same render, 32 orbiting voices, 60 s,
blocks of 512 frames at 48 kHz (10.7 ms each). 8 of the 32 voices have a panning strength of 0 and get no cues. The
numbers are means over 5 × 1000 blocks, from a non-LTO editor build on a loaded machine.

| setting | whole mix block µs | cue step µs (32 calls) |
|---|---|---|
| off | 228 | 0.9 (timer overhead; flat voices return at once) |
| on | 266 | 40 |

With the option on, the cues cost about 1.6 µs per voice per block for the 24 voices that have cues. That is 40 µs
per 10.7 ms block, or 0.4% of one core.
