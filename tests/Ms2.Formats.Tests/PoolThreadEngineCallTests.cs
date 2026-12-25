using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every place in game/ that runs code on another thread (Task.Run, ContinueWith, a Thread, the thread pool, Parallel,
/// WorkerThreadPool, ConfigureAwait(false), a timer) is in the reviewed table below. Its body makes no direct engine call
/// (GD, ProjectSettings, OS, the servers, a deferred call, a new engine object), or the table names the gate it runs under.
/// An engine call made on a worker after the quit reached the engine's teardown and crashed the exit (SIGSEGV, exit 139):
/// Godot frees the script languages, the servers and the message queue in Main::cleanup, after the tree has left
/// (godot_linuxbsd.cpp:122-126, scene_tree.cpp:861-863, main.cpp:5259-5382, Godot 4.7.2). A new place fails here until it
/// is reviewed and added; the calls a body makes through other methods are what the review checks (the reasons below).
/// </summary>
public class PoolThreadEngineCallTests
{
    /// <summary>A reviewed place: the file under game/, a text its statement holds, and why it is safe.</summary>
    sealed record Site(string File, string Key, string Gate, string Why);

    static readonly Site[] Reviewed =
    {
        new("audio/FieldAudio.cs", "SafeDecode.Try(clip, () => MpegStream.Open(clip.Mp3), out var failure)", "sink.Gate",
            "DecodeSegmentInto, every music segment made ready (the cue's, the next one's, an outgoing voice's): the bank payload " +
            "read (SoundClip.Mp3, Fsb5.ReadPayload, a file read), MpegStream, MpegFrameRun, " +
            "SafeDecode and ToBytes are Ms2.Audio (no engine); the warnings and the stream builds run under sink.Gate while " +
            "sink.Closed is unset (closed on uncarried _ExitTree, DropCarriedMusic, and MusicCarrier._ExitTree); the segment goes to the main thread"),
        new("audio/FieldAudio.cs", "if (!System.Threading.Volatile.Read(ref poolClosed)) result = work();", null,
            "OnPool, PredecodeHitSounds' attack materials read ahead (SkillDamageTable.AttackMaterials, Ms2.Ui, its load under " +
            "the table's lock), no engine; skipped once _ExitTree sets poolClosed; the warning goes through EngineCalls and the " +
            "result goes to the main thread (its queue, drained in _Process)"),
        new("audio/FieldAudio.cs", "MusicLongPause.Measure(ready ?? lib.ResolveSegment(seg))", null,
            "MeasurePause, whether one music segment is a long pause: the bank payload read (SoundClip.Mp3, a file read), " +
            "MpegStream, MpegStreamCursor and MpegDecoder are Ms2.Audio (no engine); the warning goes through EngineCalls, the " +
            "answer goes into the music state's concurrent map"),
        new("audio/FieldAudio.cs", "Task.Run(PredecodeWork)", null,
            "PredecodeEvents' one reader of the sounds read ahead (PredecodeWork, PredecodeList, PredecodeOne; it stops once " +
            "_ExitTree sets poolClosed): the lists it runs (the effect files' EffectTable.SoundEvents, the file read and parse " +
            "under the table's lock, Ms2.Formats; PredecodeFootsteps' grounds, a snapshot of the field's entities, their " +
            "MapAttribute read from dictionaries built at load, GroundEffectTable.SoundsOfGrounds under its lock, Ms2.Audio; " +
            "PredecodeDropSounds' item table, ItemDropTable, Ms2.Formats, its list kept under dropSoundGate), the event lookup " +
            "(SoundLibrary.ResolveEventClips, the bank file opened by Fsb5 the first time, its caches under the library's gate), " +
            "the bank read, MpegDecoder, the fade-in bytes (EventFadeIn) and the channel correlation (Player3DOutput.Channels) are " +
            "Ms2.Formats and Ms2.Audio (no engine); its own state is its thread's only, the clips played first are a concurrent " +
            "map; the warnings go through EngineCalls, and the stream is built on the main thread (its own queue, drained in " +
            "_Process)"),
        new("audio/UiAudio.cs", "KeepPredecoded(batch, clip, key, baked)", null,
            "PredecodeHud, the HUD's own short system sounds read ahead: SafeDecode (MpegDecoder) and the fade-in bytes " +
            "(EventFadeIn) are Ms2.Audio (no engine); the batch's generation (PredecodeBatches, Ms2.Audio) is read with Volatile; " +
            "the warning goes through EngineCalls, and the stream is built on the main thread (KeepPredecoded, its own queue " +
            "drained in _Process)"),
        new("audio/UiAudio.cs", "LandDecoding(clip, (key, keep), d, frames, baked)", null,
            "WithWave, one UI wave for the plays that wait for it: a kept one by Bake as PredecodeHud's (SafeDecode and EventFadeIn), " +
            "another's frames read from its bank (SoundClip.Mp3 under the clip's lock, MpegStream.Open), all Ms2.Audio, no engine; " +
            "the warning through EngineCalls, and the stream is built and the play started on the main thread (LandDecoding, " +
            "the same queue drained in _Process)"),
        new("audio/AmbientSounds.cs", "SafeDecode.Try(clip, () => EventLoopPcm.Open(clip.Mp3, key.Item2), out var failure)", null,
            "MpegFrameRun into a kept buffer, or a long loop's frame offsets (MpegStream), the channel correlation and power share and the fade-in (EventLoopPcm, Ms2.Audio: no engine); the warning goes through EngineCalls"),
        new("audio/AmbientSounds.cs", "fa?.PredecodeEvent(id)", null,
            "an ambient event that does not loop, its waves decoded ahead: the event lookup and the decode are the drop sounds' " +
            "(SoundLibrary.ResolveEventClips under the library's gate, FieldAudio.PredecodeOne: no engine, the stream built on the " +
            "main thread); the warning goes through EngineCalls, and the ready mark is set on the main thread (started, drained in " +
            "_Process)"),
        new("audio/AmbientSounds.cs", "started.Enqueue(() => Start(sound, key, pcm))", null,
            "bytes only (EventLoopPcm, Ms2.Audio: no engine); the stream is built and the buffer returned on the main thread, or " +
            "returned here (EventLoopPcm.Release, no engine) when the field left while it decoded"),
        new("flow/GameFlow.cs", "SoundLibrary.Shared(dir, voice).ReadAheadCueStart(login, token)", null,
            "ReadAheadLoginBgm, the login music's first segment read ahead: the sound library (FevProject.Load, the table of " +
            "libraries under its lock), the bank open and the payload read (SoundLibrary, Fsb5, under the library's gate and the " +
            "clip's lock) are Ms2.Audio (no engine); without a table row the login field's cue (FieldAudio.FieldBgmById: " +
            "FieldData and FieldBgmSpec, Ms2.Formats PackSet reads, no engine); the table cue, voice and read ahead's token are taken on " +
            "the main thread first; the log lines go through EngineCalls"),
        new("audio/FieldAudio.cs", "SoundLibrary.Shared(dir, voice).ReadAheadCueStart(cue, token)", null,
            "ReadAheadFieldBgm, a field's music cue's first segment read ahead at its load start: the cue (FieldBgmCue: " +
            "FieldData's shared index and FieldBgmSpec, Ms2.Formats PackSet reads, no engine), the sound library, the bank " +
            "open and the payload read (Ms2.Audio, as ReadAheadLoginBgm's); the voice, the playing cue and the read ahead's token are " +
            "taken on the main thread first; the log lines go through EngineCalls"),
        new("scripts/DeviceTextures.cs", "s.Trim()", null,
            "Open, the converted textures' folder kept under its limit: TextureStore.Trim is Ms2.Formats (file times, lengths and " +
            "deletes, no engine); the folder's path is made before the task starts; the warning goes through EngineCalls"),
        new("scripts/DeviceTextures.cs", "store.Value.Write(key, t)", null,
            "Keep, one converted texture written: TextureStore.Write is Ms2.Formats (LZ4 and a file, no engine) over a byte array " +
            "nobody writes to; the store, whose opening calls the engine, was opened by Fit's read of the same key before the task " +
            "starts; the count is Interlocked and the warning goes through EngineCalls"),
        new("scripts/SetupScreen.cs", "UiCode.Build(data, servers, progress)", null,
            "the setup build: UiGenerator, crossgen2, src tables; the folders are read on the main thread first (UiCode.RootPath, " +
            "UiCode.ServerFolders, " +
            "Precompiled.AssemblyDirs) and its log lines go through EngineCalls (DataCache, UiCode, Precompiled.Compile too)"),
        new("scripts/DataCache.cs", "BuildLanguage(packs, QuestConfig.Of(packs, language), s, built, null, failed, wanted)", null,
            "PrepareLanguage, a chosen language's table files: src tables; the cache folder (UiCode.RootPath) is read on the main thread " +
            "first and the log lines go through EngineCalls"),
        new("scripts/world/FieldContents.cs", "Npcs(packs); Regions(packs);", null,
            "src tables; the options (whose first load calls the engine) are read on the main thread first"),
        new("scripts/DataCache.cs", "BuildTablesOnce(packs, tables)", null,
            "TablesOnce, the table files when no setup step built them: src tables, as the setup's own build; the options and the cache folder " +
            "(UiCode.RootPath) are read on the main thread first and the log lines go through EngineCalls"),
        new("scripts/Field.cs", "FieldMap.Load(packs, f, fieldName)", null,
            "staged field load off-thread parse: UiCode.RootPath is initialized on the main thread first; AssetIndex.For, FlatLibrary, and FieldMap.Load are pure Ms2.Formats reads over PackSet with no engine calls; awaited on the main thread while polling NextFrame"),
        new("scripts/Field.cs", "_ = DateTime.Now", null,
            "the PC's time zone read ahead (TimeZoneInfo.Local: the BCL reads and parses the zone file once per process, under " +
            "its own lock); no engine call"),
        new("scripts/Field.cs", ".ContinueWith(static t => _ = t.Exception", null,
            "observes exceptions on an abandoned off-thread FieldMap load if the field exits the tree before awaiting loadTask; no engine call"),
        new("net/WebApiGet.cs", "client.GetAsync(url)", null,
            "WebApiGet.Get, the guild dialog's marks request (RequestHistoryGuildMarkToWeb): HttpClient and the callback only; the " +
            "callback (GuildDialogController.OnGuildMarksAnswer) parses the body (XDocument) into its own set under marksLock, " +
            "ignoring an answer of an older request (marksGeneration), and makes no engine call; the next Tick on the main thread " +
            "hands the marks to the page (ApplyHistoryGuildMarks)"),
        new("ui/WindowTables.cs", "WorldMap(packs, language)", null,
            "Prefetch, the window tables read ahead in the field's loading step: WorldMapTable, FieldMissionTable, the guild " +
            "tables, SeasonDataTable, BanTextChecker, MailTexts, GameTables (ReadWindowTables) and QuestMapGraph (Ms2.Ui/Ms2.Quest/Ms2.Formats, " +
            "PackSet reads: no engine), published through Lazy entries; the string language (an options read) is taken on the " +
            "main thread first (Field), a failed build is dropped and built again at the window's open, and the warnings go " +
            "through EngineCalls"),
        new("scripts/NavDebug.cs", "FieldNavigation.Load(", null,
            "Ms2.Navigation (no engine); the folder is globalized on the main thread"),
        new("ui/TooltipLayer.cs", "layerModel.Tables.WarmMovies", null,
            "GameTables.WarmMovies, the indexes of the movie and image archives before the first item tooltip that names a film or a " +
            "picture: PackSet lookups only (it takes calls from any thread), no engine; the one field it sets is the data's region, " +
            "the same string from any thread"),
        new("ui/UiAssets.cs", "src.WarmLibrary(k)", null,
            "MovieSource.WarmLibrary of the shared libraries (SwfMovie and ABC parses and their library layouts, as an import " +
            "reads them; no engine objects) and the font bytes; then MovieSource.Warm of the dialogs: SwfMovie and ABC parses and " +
            "the layouts (Ms2.Avm2, the per-install layout files through LayoutCache, no engine objects; its log lines go through " +
            "EngineCalls); the source is taken on the main thread, the cache folder is read by the lobby's dialogs before any " +
            "field loads, and the warning goes through EngineCalls"),
        new("ui/UiAssets.cs", "prefetched.TryAdd(name, bytes)", null,
            "PrefetchImages, the npc balloon portraits read ahead: the archive lookup and read (PackSet, no engine) into a " +
            "concurrent map; the texture cache is checked on the main thread first, and the decode and texture stay there"),
        new("ui/UiAssets.cs", "DecodeSoon(made, region, language)", null,
            "ImageSoon, an item preview's picture: the wait for its turn (a semaphore), the archive lookup and read (PackSet, no engine) outside the gate, then the Image " +
            "decode and the CallDeferred back to the main thread under EngineCalls.Gate while EngineCalls.Closed is unset; the " +
            "region and language are taken on the main thread first, the texture is made there (Arrive), a load let go meanwhile " +
            "disposes its Image under the load's lock, and the warnings go through EngineCalls"),
        new("ui/UiAssets.cs", "Task.Run(RunReads)", null,
            "RunReads, one of the AtlasReaders shared readers of the dialogs' read-ahead queue (ReadAtlases): AtlasCache.ReadPixels " +
            "(the CacheStore read and the ImageBlob LZ4 decode into ImageCache.Buffers, no engine; the store and its config are made " +
            "on the main thread by ReadsCache first), the queue and states under readGate; the entries are found on the main thread, " +
            "and the images and textures are made there (UiAssets.Atlas)"),
        new("video/VideoPlayerNode.cs", "Task.Run(() => Read(read, packs, archive, entry, inTurn))", null,
            "a movie's file read: the wait for its turn (a semaphore), the archive read and XOR (PackSet; a tooltip's film opens as a stream its decoder thread reads on) and the usm demux and decoder setup (Ms2.Video, no engine); " +
            "the entry is found on the main thread, a failure is a faulted task the main thread reports, and the playback, " +
            "textures and sound are made there (StartLoaded)"),
        new("video/VideoPlayerNode.cs", ".ContinueWith(static t => { if (t.IsCompletedSuccessfully) t.Result?.Dispose(); else _ = t.Exception; }", null,
            "a movie read the player let go (Stop while it ran): closes the movie it made (UsmVideo.Dispose, the pack's stream and " +
            "pooled buffers, Ms2.Video: no engine) or reads its exception"),
        new("ui/HudScene.CutSceneSwf.cs", "cutSceneSwfSoundReady.Enqueue(() => FinishCutSceneSwfSound(", null,
            "the swf cut scene's stream sound: SwfMovie parse and the PCM decode (no engine); the player is built on the main thread"),
        new("ui/HudScene.SceneHotkeys.cs", "Task.Run(() => SaveScreenshotOffThread(shot, img, done))", null,
            "game screenshot JPEG/PNG save (both the screen shot and the scene-only shot): Directory.CreateDirectory runs outside the gate, then Image.SaveJpg/SavePng or SaveJpgToBuffer/SavePngToBuffer and Image.Dispose under EngineCalls.Gate while EngineCalls.Closed is unset; with details on, the buffer gets its text chunks (ScreenshotDetails, Ms2.Ui, no engine) and File.WriteAllBytes outside the gate; CallDeferred back to OnScreenshotSaved runs under the gate again while it is open; errors go through EngineCalls.Warn; a save that wrote no file gives its number back and done (the scene-only shot's ScreenshotTurns.EndCapture) runs last, both interlocked writes in Ms2.Ui (no engine)"),
        new("net/LiveSession.cs", "live: send {pk.GetType().Name} failed", null,
            "a failed send: the warning goes through EngineCalls"),
        new("net/LiveSession.cs", "live: login send {pk.GetType().Name} failed", null,
            "a failed login send: the warning goes through EngineCalls"),
        new("net/LiveSession.Balance.cs", "GameTables.Shared(packs, language).CompareBalance()", null,
            "the packet log's count of the server's other balance numbers: the shared tables (GameTables, WindowTables.GuildTables, " +
            "loaded on a worker by the window tables too) and BalanceSet.Compared (Ms2.Formats, no engine); the lines go through EngineCalls"),
        new("net/LiveSession.cs", "ContinueWith(_ => active.Dispose()", null,
            "closes the socket (Ms2.Net, no engine)"),
        new("scripts/NpcBakes.cs", "Parallel.ForEach(todo,", null,
            "the setup's npc animation bakes: kf and nif reads (PackSet, KfmFile, NifFile, ModelData), AnimBake.Compute and " +
            "Serialize (structs and arrays, no engine objects) and the cache write (CacheStore); the failures are counted"),
        new("scripts/LampHeads.cs", "Parallel.For(0, models.Count,", null,
            "the setup's lamp head reads (LampHeads.BuildAll): FieldBuilder.ReadLampModel reads the model as the field's prep " +
            "workers do (FieldBuilder.ReadAsset, its texture brightness through ModelBuilder.FindTexture's PackSet lookups, no " +
            "warning) and its head and sight (LampHead, GlowTexels, LampGrid: Ms2.Formats, arrays and Godot structs only); the " +
            "results go to the worker's own array slot, the failures are counted and their lines go through EngineCalls; the progress " +
            "callback sets the setup screen's phase and share fields (read in _Process), as the npc bakes' does"),
        new("scripts/NpcBakes.cs", "Cached(kfmEntry, md) ?? await Bake(", "EngineCalls.Gate",
            "an npc model's bake at its first use: the cache read (CacheStore, AnimBake.Deserialize: no engine) or the bake " +
            "below; AnimBake.Prepare builds the texture's Image and the meshes' arrays, under EngineCalls.Gate while the quit has " +
            "not closed it; the texture and meshes are made on the main thread (AnimBake.Finish)"),
        new("scripts/NpcBakes.cs", "tcs.SetResult(BakeNow(kfmEntry, md, kfm, seqs, idle, folder))", null,
            "an npc model baked at its first use, one at a time: kf and nif reads (PackSet, KfAnimation, its FreeControllers), AnimBake.Compute and Serialize " +
            "(structs and arrays, no engine objects) and the cache write (CacheStore); the lines go through EngineCalls"),
        new("net/RemoteBakes.cs", "Cached(b.Gender, g, md) ?? BakeNow(", "EngineCalls.Gate",
            "an other player's body bake, one per body at a time: the cache read (CacheStore, AnimBake.Deserialize: no engine) or " +
            "the bake (PackSet reads, NifFile, KfAnimation, AnimBake.Compute and Serialize: structs and arrays, no engine objects; " +
            "the cache write, CacheStore); the generation's key table and bake time are read by the main thread only once the task " +
            "completed; AnimBake.Prepare builds the texture's Image and the meshes' arrays under EngineCalls.Gate while the quit has " +
            "not closed it, and the texture and meshes are made on the main thread (AnimBake.FinishStep); the lines go through EngineCalls"),
        new("net/RemoteBakes.cs", "BaseOfDir(gender, gender == 0", null,
            "an other player's body keys at the field's load, one thread per body: the action table's names (ActionAnims.TableKeys, " +
            "the table built under its PackSet's lock), the weapon actions and skill motions (PackSet reads and Exists, SkillTable), " +
            "the seen keys (CacheStore read); the main thread reads the set only through the task's Result"),
        new("net/RemoteBakes.cs", "Task.Run(PrepareCode", null,
            "the bake's methods compiled ahead of the first spawn (RuntimeHelpers.PrepareMethod only, no call of them; the type's " +
            "static constructor already ran on the main thread)"),
        new("net/RemoteBakes.Setup.cs", "Parallel.For(0, 2, gender =>", null,
            "the setup's other player body bakes, one per body: PackSet reads, NifFile, ModelData, KfAnimation, AnimBake.Compute and " +
            "Serialize (structs and arrays, no engine objects) and the cache write (CacheStore); the lines go through EngineCalls"),
        new("net/RemoteBakes.cs", "ConvertArrays(m, entry, corr)", "EngineCalls.Gate",
            "an other player's item mesh moved onto the body bake's bones: ModelBuilder.MeshArrays builds the mesh's Godot arrays and " +
            "the loop rewrites them (structs and packed arrays), all under EngineCalls.Gate while the quit has not closed it; the " +
            "mesh is made on the main thread once the task completed; a failure's line goes through EngineCalls"),
        new("net/RemoteBakes.cs", "t.Result?.Arrays is { } a", "EngineCalls.Gate",
            "ReleaseGen, an item mesh conversion still on its worker when its generation is let go: once it ends, its Godot arrays " +
            "are disposed under EngineCalls.Gate while the quit has not closed it; nothing else"),
        new("net/RemoteBakes.cs", "t.Result is { } r) lock (EngineCalls.Gate)", "EngineCalls.Gate",
            "the field's exit with a body bake still being made: once its work ends, the bake it hands back (never finished, so " +
            "only its Image and mesh arrays are held) is released (AnimBake.Release) under EngineCalls.Gate while the quit has " +
            "not closed it"),
        new("net/RemoteBakes.cs", "to.Write(piece, key, bytes, onlyConfig: true)", null,
            "WriteSeen, a body's seen clip keys stored after the writes before it: the cache write (CacheStore, file IO, no " +
            "engine), a thread id compare (EngineCalls.OnMainThread) and an Interlocked count; the warning goes through EngineCalls"),
        new("scripts/CrashReport.cs", "Task.Run(() => CrashDetails.AddTo(kept, input, written.Set))", null,
            "AddDetails, a crashed run's kept log with what the system knows of its end: CrashDetails, CrashLogText and RuntimeStderr " +
            "are Ms2.Ui (files, the system's tools as child processes with a time limit, no engine), written.Set is a .NET event; the engine's values are read " +
            "on the main thread first"),
        new("scripts/movement/ActionAnims.cs", "Task.Run(Run)", null,
            "Prefetch, a body's cast sequences read ahead of their first play: BodySequences.Entry (Ms2.Formats), ModelBuilder.LoadKf " +
            "(PackSet read, NifFile, KfAnimation: no engine), the companion xml keys (a dictionary built with the body and only read " +
            "after) and ModelBuilder.SampleBones (arrays of floats, no engine objects); each sequence's state is under its own lock " +
            "and the counters are Interlocked; it stops once DropPrefetch sets prefetchDropped, and the clip is built on the main " +
            "thread (TakePrefetched, ClipCache.Build)"),
        new("scripts/movement/ActionAnims.cs", ".ContinueWith(_ => Run(), TaskScheduler.Default)", null,
            "Prefetch's later batch for the same body, run after the one before it (the same Run as the Task.Run(Run) row)"),
        new("scripts/movement/ActionAnims.cs", "Task.Run(ReadKeys)", null,
            "ActTextKeys, the own body's idle bore text keys for the field's own preload: BodySequences.Entry (Ms2.Formats), the " +
            "pack set's shared kfs (KfShare, under its own lock) or ModelBuilder.LoadKf on a miss (PackSet read, NifFile, " +
            "KfAnimation: no engine) with the companion xml keys, an Interlocked count, and a new list of strings it returns"),
        new("scripts/movement/ActionAnims.cs", ".ContinueWith(_ => ReadKeys(), TaskScheduler.Default)", null,
            "ActTextKeys run after the body's queued prefetch (the same ReadKeys as the Task.Run(ReadKeys) row)"),
        new("scripts/movement/ActionAnims.cs", "try { ReadBody(packs, bodyDir); }", null,
            "WarmBody, the creation page's body read ahead of its first pose change: PackSet reads and Exists, KfmFile.LoadEntry and " +
            "KfCompanionKeys (Ms2.Formats, no engine), under the lock of its PackSet's data as every other ReadBody"),
        new("net/EffectPreload.cs", "Task.Run(() => f.Parts = table.Get(f.Xml))", null,
            "an effect file's parts ahead of its preload steps: EffectTable.Get (Ms2.Formats under its own lock, no engine)"),
        new("net/EffectPreload.cs", "Task.Run(() => ParseScenes(f))", null,
            "an effect file's new scenes ahead of its preload steps: CombatLayer.ParseScene (PackSet, NifFile, EffectScene: no " +
            "engine; its warning goes through EngineCalls) and ModelBuilder.FindQuiet (PackSet lookups, no warning)"),
        new("net/EffectPreload.cs", "Task.Run(() => DecodeTextures(f))", null,
            "an effect file's texture pixels ahead of its preload steps: ModelBuilder.DecodeOffThread reads the entry, then builds " +
            "and loads the Image under EngineCalls.Gate while the quit has not closed it (its warning goes through EngineCalls); a " +
            "preload that left the tree has the worker dispose its images under the same gate; the textures are made on the main " +
            "thread (ModelBuilder.Dds)"),
        new("net/EffectInstance.Glow.cs", "GlowTexels.Emitted(packs.Read(archive, entry), alpha, 1f)", null,
            "a glowing effect part's texture emission under the path tracer (the effect glow option): ModelBuilder.FindTexture " +
            "with no warning (PackSet lookups), the archive read (PackSet) and GlowTexels.Emitted (Ms2.Formats pixels): no " +
            "engine; the result goes to a volatile field (EffectGlow.Emission.Fill) the main thread reads"),
        new("net/ProfileImageService.cs", "Task.Run(() => DecodeOffThread(g, into))", null,
            "a downloaded profile picture or guild mark: the capped file read (System.IO) and the header check (UgcImageInfo, no " +
            "engine) outside the gate, then the Image built, loaded and handed over under EngineCalls.Gate while the quit has not " +
            "closed it and the service has not left (its _ExitTree disposes the images not yet taken under the same gate); " +
            "_Process hands it to the main thread, which renames the file and makes the texture"),
        new("net/ProfileImageService.cs", "Task.Run(() => s.DecodeOffThread(g, into))", null,
            "a ranking board picture already in the download folder (Warm): the same DecodeOffThread as a download, so the capped " +
            "file read (System.IO) and the header check (UgcImageInfo, no engine) run outside the gate and the Image is built, " +
            "loaded and handed over under EngineCalls.Gate while the quit has not closed it and the service has not left; " +
            "_Process hands it to the main thread, which makes the texture (or deletes a file that is not such a picture)"),
        new("net/ProfileImageService.cs", "Task.Run(() => DecodeLookOffThread(g, into))", null,
            "a cube look (a downloaded one or one already in the folder, both through DecodeLook): the capped file read (System.IO) " +
            "and the look's DDS cut out of it (CubeLooks.LookDds, no engine) outside the gate, then the Image loaded through the " +
            "header fix (DdsPixels.ForGodotReader) and handed over under EngineCalls.Gate while the quit has not closed it and the " +
            "service has not left (its _ExitTree disposes the images not yet taken under the same gate); _Process hands it to the " +
            "main thread, which makes the texture"),
        new("net/ProfileImageService.cs", "Task.Run(() => ReadUploadFile(g))", null,
            "an off-thread UGC upload file read: the path is resolved and checked on the main thread (UgcFileService.Global) before " +
            "the task starts; ReadUploadFile (ProfileImages.ReadUploadFile) only calls System.IO.FileInfo and File.ReadAllBytes (no engine calls), " +
            "and _Process delivers the byte buffer back on the main thread"),
        new("net/ProfileImageService.cs", "Task.Run(() => svc.PrepareUploadOffThread(job))", null,
            "an off-thread UGC upload preparation: all source/destination paths are resolved and checked on the main thread " +
            "(UgcFileService.Global / GlobalUnderRoot) before the task starts; file reads, header checks (UgcImageInfo), DDS fix " +
            "(DdsPixels.ForGodotReader), managed DXT5 encoding (UgcUploadFormat.EncodeDxt5Dds), zlib compression and writes run outside " +
            "the gate; Godot Image decode/resize/SavePngToBuffer runs and disposes under EngineCalls.Gate while !dropped && !EngineCalls.Closed, " +
            "and _Process delivers the immutable UgcPrepareOutcome back on the main thread"),
        new("net/BannerImageService.cs", "Task.Run(() => DecodeOffThread(g, gen, into))", null,
            "a downloaded web banner image: capped file read and UgcImageInfo header check outside the gate, then Image decode " +
            "and handoff via BannerDecodeGate under EngineCalls.Gate while quit has not closed it and the decode generation is " +
            "still current (_ExitTree and ReleaseAll advance the generation and dispose queued images under the gate); _Process " +
            "hands it to the main thread for rename and texture"),
        new("net/NpcLayer.cs", "ReadClips(kfmEntry, folder, md, kfm, companion)", null,
            "the clips of an npc model read on the main thread (a row no prep had, spawned in play), from its spawn on: ReadClips, " +
            "the same read the prep's ReadModel makes (KfAnimation, NifFile and the companion keys from PackSet reads, " +
            "OffscreenAnimation.Reach over the model's bones and meshes, which nothing changes after the load; Ms2.Formats, no " +
            "engine); its warnings are kept in the result and pushed by the main thread when it takes the clips (TakeClipRead)"),
        new("net/EquipApplier.Prep.cs", "Task.Run(() => ReadGear(batch))", null,
            "entering players' worn models ahead of the dress, each model once for every prep that lists it: KfmFile, NifFile and " +
            "ModelData from PackSet reads (ModelBuilder.ReadModelOff, Ms2.Formats, no engine; the load warnings are kept in the " +
            "model and pushed by the main thread in its first Take) and ModelBuilder.FindQuiet (PackSet lookups, no warning), the " +
            "worn items' effect files and nifs (EffectTable, EffectNif.ReadOff) and the ridden mount's files (Mount.ReadOff), read " +
            "the same way; the main thread only reads a model after the task ends"),
        new("net/EquipApplier.Prep.cs", "Task.Run(read)", null,
            "the item table files of entering players' gear ahead of the models' list, each file once for every prep that needs it: " +
            "PackSet lookups, and the itemdata and itemmodel files parsed into a result of the read's own (ReadItems, ReadItem, " +
            "ReadModels; PackXml, no engine), which the main thread puts into the tables after the task ends; or ItemDataTable.Get, " +
            "which any thread may ask (each file read once behind its Lazy)"),
        new("net/EquipApplier.Prep.cs", "Task.Run(() => DecodeGear(decode))", null,
            "entering players' texture pixels ahead of the dress, each texture once for every prep that needs it: ModelBuilder." +
            "DecodeOffThread reads the entry, then builds and loads the Image under EngineCalls.Gate while the quit has not closed " +
            "it, and sets it on the texture under the same gate; a texture every prep let go meanwhile (its players or the layer " +
            "left) has the worker dispose its image under that gate; the textures are made on the main thread (ModelBuilder.Dds)"),
        new("net/NpcLayer.Prep.cs", "Task.Run(() => ReadModel(p))", null,
            "a field npc's model ahead of its prep step or spawn: KfmFile, NifFile and ModelData from PackSet reads (Ms2.Formats, " +
            "no engine; the load warnings are pushed by the main thread when it takes the model) and ModelBuilder.FindQuiet (PackSet " +
            "lookups, no warning); the layer's kfm index is only read after its constructor"),
        new("net/NpcLayer.Prep.cs", "Task.Run(() => DecodeTextures(p))", null,
            "a field npc model's texture pixels ahead of its prep step or spawn: ModelBuilder.DecodeOffThread reads the entry, then " +
            "builds and loads the Image under EngineCalls.Gate while the quit has not closed it; a layer whose field left has the " +
            "worker dispose its images under the same gate; the textures are made on the main thread (ModelBuilder.Dds)"),
        new("scripts/ModelBuilder.cs", "Task.Run(() => DecodeOffThread(archive, entry))", null,
            "a texture entry an actor waits for (an npc face's emotion frames, TextureEntryLoaded): ModelBuilder.DecodeOffThread " +
            "reads the entry, then builds and loads the Image under EngineCalls.Gate while the quit has not closed it; the main " +
            "thread takes the done task, makes the texture (Stage, TextureEntry) or disposes a done one nobody asked for again " +
            "(SweepPreloads)"),
        new("scripts/ModelBuilder.cs", "ContinueWith(static t =>\n", "EngineCalls.Gate",
            "DropPreloads, a texture entry still decoding when the field leaves: once its worker ends, its Image is disposed " +
            "under EngineCalls.Gate while the quit has not closed it, and an Interlocked count; nothing else"),
        new("scripts/FieldBuilder.Prep.cs", "Task.Run(() => PrepLoop(decoded))", null,
            "the field build's model prep, two workers a bounded window ahead of the build: FieldBuilder.ReadAsset (NifFile, " +
            "ModelData, KfAnimation, EffectScene, PhysXCollision from PackSet reads, Ms2.Formats, and Godot structs only: the " +
            "collision shapes are made by the main thread, which also pushes the read's warnings) and ModelBuilder.FindQuiet " +
            "(PackSet lookups, no warning); ModelBuilder.DecodeOffThread reads the entry, then builds and loads the Image under " +
            "EngineCalls.Gate while the quit has not closed it, and the worker hands it over or, once the prep ended " +
            "(EndPrep sets prepDropped under the same gate), disposes it there; the textures are made on the main thread " +
            "(ModelBuilder.Dds); a failed read's line goes through EngineCalls"),
        new("audio/StreamFeed.cs", "new Thread(Run)", null,
            "StreamFeeder, the streamed voices' feeder: the decode is Ms2.Audio (MpegStreamCursor, no engine); its engine calls " +
            "(the playbacks' frame counts and pushes, the deferred drain call) run under lock (EngineCalls.Gate) while EngineCalls.Closed " +
            "is unset, and a voice is taken off (StreamFeed.Stop) before its player is freed"),
        new("audio/InstrumentAudio.cs", "new Thread(FeederLoop)", null,
            "InstrumentAudio's MIDI feeder thread: MidiOutput.OnTimer and MidiSynth.Mix are Ms2.Audio (no engine) using a thread-safe " +
            "non-engine clock; its engine calls (playback frame counts, PushBuffer, deferred idle stop) run under lock (EngineCalls.Gate) " +
            "while EngineCalls.Closed is unset, and _ExitTree stops playback and joins the feeder before freeing"),
        new("scripts/FieldLights.cs", "grid.BuildLattice();", null,
            "the lamp grid's left-out light, baked from the dusk: LampGrid.BuildLattice is Ms2.Formats (no engine) and reads the " +
            "cells and the lights that do not cycle, which nothing sets after the build; the time and the allocation count are " +
            "System calls; the textures and the shader globals are made on the main thread (FieldLights.PollLattice)"),
        new("scripts/SkySight.cs", "SkyVisibility.Bake(tris, cuts, token, albedo: albedo)", null,
            "the night sky visibility's bake: the cutout meshes' triangles and alpha maps (RtCasterSet, CutoutMaps, Ms2.Formats) " +
            "and SkyVisibility.Bake (TriangleBvh, Ms2.Formats) use no engine; the base maps come from ModelBuilder.DecodeQuiet " +
            "(FindQuiet's PackSet lookups, then DecodeOffThread builds and loads the Image under EngineCalls.Gate while the quit " +
            "has not closed it), and SkySight.Pixels reads, converts and disposes each one under the same gate while the quit has " +
            "not closed it; the texture and the shader globals are made on the main thread (SkySight.Poll)"),
        new("scripts/SkySight.cs", ".ContinueWith(_ => cancel.Dispose())", null,
            "SkySight.Release on a bake still running: disposes the cancel source once the bake ends (no engine call)"),
        new("scripts/StallRecorder.cs", "new Thread(sampler.Run)", null,
            "the stall recorder's sampler (off unless MS2_STALL is set): reads /proc and writes its TSV, no engine call; the recorder stops and joins it when it leaves the tree"),
        new("scripts/UpdateCheckHost.cs", "Task.Run(() => RunCheckOffThread(", null,
            "daily GitHub release update check: plain HTTPS GET and JSON/cache read/write in Ms2.Formats outside the gate, then stores result in a volatile holder and runs CallDeferred back to CheckCompleted under EngineCalls.Gate while EngineCalls.Closed is unset"),
        new("ui/UiAssets.cs", "f.GetHeight(16)", "EngineCalls.Gate",
            "ReadTextFonts, the system font every text falls back to: made and measured once under EngineCalls.Gate while EngineCalls.Closed " +
            "is unset, for its file is found and opened by that; the main thread has the font only through the task's result (Fallback), " +
            "and makes its own when the quit came first"),
        new("ui/UiAssets.cs", "Task.Run(() => { foreach (var f in FontCache.TextFonts)", null,
            "ReadTextFonts, the bytes of the text fonts: the install's TTF file or its build from the font library (FontCache, TtfWriter, " +
            "SwfMovie; no engine), published through Lazy entries; the engine's fonts are made of them on the main thread"),
        new("ui/LauncherScene.cs", "new UiMovie(assets, movie)", null,
            "the backdrop of the page before the login: the movie's layout (UiAssets.LoadLayout, a copy of its own; JSON, no engine) and the " +
            "names of its atlases, given to the readers' queue (ReadAtlases: pack lookups under its locks; AtlasCache.ReadsCache was asked on " +
            "the main thread first); the nodes and textures are made on the main thread from the task's result"),
        new("ui/LauncherScene.cs", "Task.Run(CompileBackdrop)", null,
            "code compiled ahead of its first run (CodeAhead: RuntimeHelpers.PrepareMethod only, which calls none of it and runs no " +
            "static initialiser)"),
        new("ui/LauncherScene.cs", "Task.Run(phone ? CompilePhone : CompileDesktop)", null,
            "code compiled ahead of its first run, as CompileBackdrop"),
        new("ui/PhoneUi.cs", "Task.Run(CompileShop)", null,
            "the npc shop's phone page and the parts all phone windows share, compiled ahead of the first open, as CompileBackdrop"),
        new("ui/native/NativeWindowArt.cs", "Task.Run(() => new NativeWindowArt(assets, movie, ask))", null,
            "a native window's pictures laid out before its first open: reads the movie's layout (UiAssets.ReadLayout under its lock: " +
            "one copy for all of them, read only, its symbols kept in a concurrent map) " +
            "and fills lists of rectangles, atlas file names and maths structs; textures, atlases and fonts are taken on the main " +
            "thread after it took the task (Finish), no engine call; a main thread that needs them first runs it itself (AheadTask)"),
        new("ui/native/NativeWindowArt.cs", "var art = new NativeWindowArt(assets, movie, ask)", null,
            "the same for a window that opens at once, which gives the names of its atlases to the readers' queue as well " +
            "(ReadAtlases: pack lookups under its locks)"),
        new("ui/native/PhoneArt.cs", "Task.Run(() => new PhoneArt(assets, m, names)", null,
            "the phone windows' frames and icons made larger before the first open: reads the layouts as NativeWindowArt does and the atlas " +
            "pages from the pack set, scales them in its own byte arrays; each Image it makes for that is built, used and disposed under " +
            "EngineCalls.Gate while the quit has not closed it (Gated; the work ends there otherwise); the textures are made on the main " +
            "thread when a frame or an icon is first drawn (Stretched.Texture, Icon)"),
        new("tests/ShaderCompileCheck.cs", "Thread.Sleep((int)((LimitSeconds + 60) * 1000))", null,
            "the shader compile check scene's watchdog: sleeps past the scene's own time limit, then ends the process if the scene has not finished; no engine call"),
        new("tests/ShaderCompileCheck.cs", "Thread.Sleep(20000)", null,
            "the shader compile check scene's exit timer: ends the process 20 s after the scene's quit if the engine's own shutdown stalls; no engine call"),
        new("tests/ShaderCompileCheck.cs", "Task.Run(() => c.Record(\"worker error\"))", null,
            "the shader compile check scene's self-check: logs a made-up error from a pool thread into its own error log (a list of strings under a lock) and waits for it; no engine call"),
        new("tests/ShaderCompileCheck.cs", "Task.Run(() => capture.Record(\"injected error (show)\"))", null,
            "the shader compile check scene's SHADERCHECK_INJECT=show hook (a test of the check itself): logs a made-up error from a pool thread into the scene's error log and waits for it; no engine call"),
        new("tests/ShaderCompileCheck.cs", "Task.Run(() => capture.Record(\"injected error (late)\"))", null,
            "the shader compile check scene's SHADERCHECK_INJECT=late hook: the same, after the batch was judged; no engine call"),
        new("tests/ItemIdleCheck.cs", "if (mb.FindQuiet(Name) != plain)", null,
            "the item idle check's worker lookup scene (WorkerLookupKeepsOutOfEffectBuilds): the worker only calls ModelBuilder.FindQuiet " +
            "(FindTexture with no effect folder and no warning, then the static FindTexture over PackSet.FindByFileName under the " +
            "pack set's lock, Ms2.Formats: no GD, ProjectSettings, OS, server, deferred call or new engine object) and counts with " +
            "Interlocked/Volatile on a plain int array; the scene sets its stop flag and waits for the task before it goes on"),
        new("tests/ShopBannersAndDesignerCheck.cs", "Task.Run(Accept)", null,
            "the shop banner check's own loopback proxy: accepts connections and answers with picture bytes made on the main thread " +
            "before it starts (System.Net.Sockets, counters by Interlocked, no engine); it ends when the check stops its listener"),
        new("tests/UpdateCheckScene.cs", "Task.Run(Serve)", null,
            "the update check scene's own loopback release feed: answers each request with bytes made before it starts " +
            "(System.Net.Sockets, a volatile counter, no engine); it ends when the check stops its listener"),
        new("tests/PlayerFilesCheck.cs", "using var client = listener.AcceptTcpClient()", null,
            "the web answer check's own loopback server: it accepts one connection and writes the answer (System.Net.Sockets, no " +
            "engine), and the check waits for it before it goes on"),
        new("tests/OptionsThreadsCheck.cs", "new Thread(() =>", null,
            "the options-threads check scene: reads the options from 8 threads on purpose and joins them before it quits"),
        new("tests/FieldMaterialFormCheck.cs", "GC.WaitForPendingFinalizers()", null,
            "the field material list check: the worker only collects and waits for the finalizers, so that unused material copies are " +
            "destroyed off the main thread while the main thread goes through the list (the case it checks); the scene waits for the " +
            "task in every round"),
        new("tests/UiAssetsShareCheck.cs", "new Ui.Native.NativeArt(new UiAssets(packs))).Symbol(movie", null,
            "the shared layout check: four readers on purpose at once, as NativeWindowArt's worker reads (UiAssets.ReadLayout under " +
            "its lock, LayoutSymbols; pack reads and JSON, no engine); the check waits for all four"),
        new("tests/OptionNativeCheck.cs", "copy.SavePng(path)", null,
            "the options window check: packs a picture into its file from a copy of the bytes that only the worker has; the check " +
            "waits for all of them before it quits, and one that could not be written fails it"),
    };

    static readonly Regex Entry = new(
        @"Task\.Run\(|Task\.Factory\.StartNew\(|\.ContinueWith\(|new (System\.Threading\.)?Thread\(|ThreadPool\.\w*QueueUserWorkItem\(|" +
        @"Parallel\.(For|ForEach|Invoke)\w*\(|WorkerThreadPool\.\w+\(|\.ConfigureAwait\(false\)|new (System\.Threading\.)?Timer\(");

    static readonly Regex EngineCall = new(
        @"\b(GD|ProjectSettings|OS|Engine|ResourceLoader|RenderingServer|DisplayServer|AudioServer|PhysicsServer[23]D|Input|Time)\.\w+|" +
        @"CallDeferred|Callable\.From|EmitSignal|\bGetTree\(\)|new (Godot\.)?\w*(Texture\w*|Image|AudioStream\w*|Mesh|Material|Shader|Node\w*)\b");

    [Test]
    public void EveryWorkerThreadEntryIsReviewedAndMakesNoDirectEngineCall()
    {
        var game = GameDir();
        var found = new List<(string File, int Line, string Body)>();
        foreach (var path in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/');
            if (rel.StartsWith(".godot/", StringComparison.Ordinal) || rel.Contains("/obj/")) continue;
            var text = File.ReadAllText(path).Replace("\r\n", "\n");
            foreach (Match m in Entry.Matches(text))
                found.Add((rel, text[..m.Index].Count(c => c == '\n') + 1, Statement(text, m.Index)));
        }

        var problems = new List<string>();
        var used = new HashSet<Site>();
        foreach (var (file, line, body) in found)
        {
            var sites = Reviewed.Where(s => s.File == file && body.Contains(s.Key, StringComparison.Ordinal)).ToList();
            if (sites.Count != 1)
            {
                problems.Add($"game/{file}:{line}: {(sites.Count == 0 ? "a worker-thread entry not in the reviewed table" : "matches several table rows")}");
                continue;
            }
            var site = sites[0];
            used.Add(site);
            if (site.Gate != null)
            {
                if (!body.Contains($"lock ({site.Gate})", StringComparison.Ordinal))
                    problems.Add($"game/{file}:{line}: the engine calls are not under lock ({site.Gate})");
            }
            else if (EngineCall.Match(body) is { Success: true } call)
                problems.Add($"game/{file}:{line}: a direct engine call on the worker: {call.Value}");
        }
        foreach (var s in Reviewed.Where(s => !used.Contains(s)))
            problems.Add($"game/{s.File}: the table row \"{s.Key.Split('\n')[0]}\" matches no entry (removed or changed: update the table)");

        Assert.That(found, Has.Count.EqualTo(Reviewed.Length), string.Join("\n", problems));
        Assert.That(problems, Is.Empty, string.Join("\n", problems));
    }

    /// <summary>The tables that follow the string language are read on a worker (LanguageTable, whose Task.Run stands in src): their
    /// loads make no engine call and read no option (the language is their argument).</summary>
    [Test]
    public void TheLanguageTablesLoadsMakeNoDirectEngineCall()
    {
        var text = File.ReadAllText(Path.Combine(GameDir(), "scripts", "TextTables.cs")).Replace("\r\n", "\n");
        var loads = Regex.Matches(text, @"readonly LanguageTable<\w+> (\w+) = new\(").Select(m => (Name: m.Groups[1].Value, Body: Statement(text, m.Index + m.Length - 1))).ToList();
        Assert.That(loads, Is.Not.Empty);
        Assert.That(loads, Has.Count.EqualTo(Regex.Count(text, @"static readonly LanguageTable<")));
        foreach (var (name, body) in loads)
        {
            Assert.That(EngineCall.Match(body).Value, Is.Empty, name);
            Assert.That(Regex.Match(body, @"\bGameOptions\.\w+|UiCode\.RootPath").Value, Is.Empty, name);
        }
    }

    /// <summary>The statement from the entry to the close of its argument list (comments and string contents skipped for the count).</summary>
    static string Statement(string text, int at)
    {
        int open = text.IndexOf('(', at);
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { i = text.IndexOf('\n', i); if (i < 0) break; continue; }
            if (c == '"' || c == '\'')
            {
                for (i++; i < text.Length && text[i] != c; i++) if (text[i] == '\\') i++;
                continue;
            }
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return text[at..(i + 1)];
        }
        return text[at..];
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
