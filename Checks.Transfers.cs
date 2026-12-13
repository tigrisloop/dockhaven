using System.IO;
using Dockhaven.Files;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckFileTransfers(TextWriter log)
    {
        var root = Path.Combine(Path.GetTempPath(), "dockhaven-transfer-" + Guid.NewGuid().ToString("N"));
        var from = Directory.CreateDirectory(Path.Combine(root, "from")).FullName;
        var to = Directory.CreateDirectory(Path.Combine(root, "to")).FullName;
        try
        {
            var source = Path.Combine(from, "a.txt");
            File.WriteAllText(source, "transfer check");
            var copy = TransferList.Begin(TransferKind.Copy, [source], to);
            if (!await FileOperations.CopyAsync([source], to, 0, copy) || copy.State != TransferState.Done ||
                !File.Exists(Path.Combine(to, "a.txt")) || !File.Exists(source))
                throw new InvalidOperationException($"Copy ended as {copy.State}.");
            var move = TransferList.Begin(TransferKind.Move, [source], Path.Combine(to, "moved"));
            Directory.CreateDirectory(Path.Combine(to, "moved"));
            if (!await FileOperations.MoveAsync([source], Path.Combine(to, "moved"), 0, move) || move.State != TransferState.Done ||
                File.Exists(source) || !File.Exists(Path.Combine(to, "moved", "a.txt")))
                throw new InvalidOperationException($"Move ended as {move.State}.");
            var missing = TransferList.Begin(TransferKind.Copy, [Path.Combine(from, "none.txt")], to);
            if (await FileOperations.CopyAsync([Path.Combine(from, "none.txt")], to, 0, missing) || missing.State == TransferState.Done)
                throw new InvalidOperationException("Copying a missing file was reported as done.");
            if (TransferList.HasActiveJobs) throw new InvalidOperationException("A finished transfer still counted as active.");
            log.WriteLine("PASS Files copy and move reported Done for real files and did not report a missing source as done.");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
            TransferList.Reset();
        }
    }
}
