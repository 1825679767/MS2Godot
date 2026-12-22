using System.Security.Cryptography;

namespace Ms2.Net;

/// <summary>
/// The 16 byte machine id of a GMS2 ticket login: random bytes made once and kept in a file, so one install sends the same id on every login
/// (the recordings show one id per session). Not derived from the machine, the user or any account.
/// </summary>
public static class MachineIdFile {
    /// <summary>Reads the id from <paramref name="path"/>, or makes and writes it when the file is missing or not 16 bytes (never all zeros). A file that is there but cannot be read is kept: the new id lasts for this run only. Fills <paramref name="id"/> and returns it.</summary>
    public static byte[] LoadOrCreate(string path, byte[] id) {
        if (id.Length != 16) throw new ArgumentException("machine id must be 16 bytes");
        bool unread = false;
        try {
            if (File.Exists(path)) {
                var b = File.ReadAllBytes(path);
                if (b.Length == 16 && b.Any(x => x != 0)) { b.CopyTo(id, 0); return id; }
            }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unread = true; }
        do RandomNumberGenerator.Fill(id); while (id.All(x => x == 0));
        if (unread) return id;
        string tmp = path + ".tmp" + Environment.ProcessId;
        try {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(tmp, id);
            File.Move(tmp, path, overwrite: true);   // whole or not at all: a cut-off id would be thrown away at the next start
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {   // unwritable: the id lasts for this run only
            try { File.Delete(tmp); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        }
        return id;
    }
}
