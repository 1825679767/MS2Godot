# Stack frames of large methods (Android)

On Android the client runs on Mono, which compiles each method on the phone when it is first called. Mono gives every struct
local, and every copy of a struct it makes, its own place in the method's stack frame. A method with many of them (a long
`async` method, a dispatcher with a hundred branches, a table of thousands of entries in a static initializer) gets a frame of
tens of KB.

Mono's ARM64 back end reserves a fixed number of bytes for each instruction it writes. For the load or store of a 12-byte
vector (`System.Numerics.Vector3`) that is 20 bytes, enough up to an offset of 32,760 bytes in the frame. Further out it takes
28 bytes, past 65,535 it takes 36, and Mono ends the process. The store of a `bool`, `byte` or `short` has 12 bytes and needs 16
past 65,535. This is what the log says then:

    wrong maximal instruction length of instruction 419 (expected 20, got 36)

The compiler inlines more on the phone than ahead of time, so the frame there is the one to measure.

| Method | frame before | after |
|---|---|---|
| `LiveSession.Handle` (packets) | 69,040 | 5,136 (its largest part) |
| `Field.LoadField` | 30,592 | 12,928 |
| `Translator.InsnObj` (ActionScript to C#) | 36,240 | 5,856 |
| `Decompiler.Simulate` | 23,072 | 6,848 |
| `ExperimentalOptionPage` tables | 28,192 | 6,384 |
| `CommonStringIds`, `Gms2CommonStringIds` | 27,520 | 6,976 |
| `Gms2SpecialAbilities` tables | 18,432 | 6,016 |
| `TouchHudPlaces.Default` | 16,752 | 6,512 |

Rules:

- No method of ours goes over 16 KB, half of what the compiler handles. Split it where nothing is awaited and few locals are shared; branches go in groups that
  return whether they took the packet, tables in parts that are joined.
- The scripted live runs (`MS2_LIVEDRIVE`: `LiveSession.AutoDrive`, `CombatRunSteps`) are not in Android exports.
- Godot's generated `GetGodotMethodList` and `GetGodotPropertyList` are larger (one place per listed method). They store only
  words and references, which have room at any offset, so they compile.
- Longer lengths in Mono itself would also help code that is not ours, but every phone build would then need our own runtime,
  and a frame of tens of KB still costs stack at every call. The methods are split either way.

The test `StackFrameTests` finds such a method before a phone does. It cannot know the frame, so it adds up what fills one, from
the built assemblies: the structs a method holds, passes and reads (each copy has its own place), the length of its code and 8
bytes per string literal. It does not look inside .NET's own methods: those differ between .NET versions, and the sum must not.
In the methods measured for the table and all others of 14,000 bytes or more that sum is 15,643 or more; the test asks for a
split, or for a measured frame, from 15,500 on. The length of the code alone does not tell: the
`ExperimentalOptionPage` tables had 28,192 bytes of frame in 7,599 bytes of code. To measure, let the
Mono runtime of the phone build compile the method (`mono_compile_method` of its embedding API, on an ARM64 device or an
emulator that runs ARM64 code) and read the size its first instructions take off the stack pointer.
