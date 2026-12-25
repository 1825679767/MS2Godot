# Stack frames of large methods (Android)

On Android the client runs on Mono, which compiles each method on the phone when it is first called. Mono gives every struct
local, and every copy of a struct it makes, its own place in the method's stack frame. A method with many of them (a long
`async` method, a dispatcher with a hundred branches, a table of thousands of entries in a static initializer) gets a frame of
tens of KB.

Mono's ARM64 back end reserves a fixed number of bytes for each instruction it writes. For the store of a 12-byte vector
(`System.Numerics.Vector3`) that is 20 bytes, enough up to an offset of 16,380 bytes in the frame. Further out the store takes
28 bytes, past 65,535 it takes 36, and Mono ends the process:

    wrong maximal instruction length of instruction 419 (expected 20, got 36)

The compiler inlines more on the phone than ahead of time, so the frame there is the one to measure.

| Method | frame before | after |
|---|---|---|
| `LiveSession.Handle` (packets) | over 65,535 | 5,136 (its largest part) |
| `Field.LoadField` | 30,592 | 12,928 |
| `Translator.InsnObj` (ActionScript to C#) | 36,240 | 5,856 |
| `Decompiler.Simulate` | 23,072 | 6,848 |
| `ExperimentalOptionPage` tables | 28,192 | 6,384 |
| `CommonStringIds`, `Gms2CommonStringIds` | 27,520 | 6,976 |
| `Gms2SpecialAbilities` tables | 18,432 | 6,016 |
| `TouchHudPlaces.Default` | 16,752 | 6,512 |

Rules:

- No method of ours goes over 16 KB. Split it where nothing is awaited and few locals are shared; branches go in groups that
  return whether they took the packet, tables in parts that are joined.
- The scripted live runs (`MS2_LIVEDRIVE`: `LiveSession.AutoDrive`, `CombatRunSteps`) are not in Android exports.
- Godot's generated `GetGodotMethodList` and `GetGodotPropertyList` are larger (one place per listed method). They hold no
  vectors, so they compile.
