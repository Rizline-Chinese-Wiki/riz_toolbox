using System.Text;

namespace RizToolbox.Creator.ObserverHost;

internal static partial class Program
{
    private sealed partial class RecordedSession
    {
        private CancellationToken _stop;
        private bool _following;
        private int _fileNumber = 1, _offset, _observedLength;
        internal bool IsLive => _stop.CanBeCanceled;

        internal static RecordedSession Follow(string path, CancellationToken stop)
        {
            var record = new RecordedSession(path) { _stop = stop };
            Check(record._id == record._directory.Name, "Wrong active diagnostic session.");
            Check(record.WriterIsActive(), "Session already closed. Use --replay with the saved directory.");
            Console.WriteLine("Following one Player session. Waiting for a recorded scene. Ctrl+C stops the observer.");
            do
            {
                record.Poll();
                if (record._items.Count > 0) return record;
                Check(record._following, "Session closed without a scene change.");
            } while (!stop.WaitHandle.WaitOne(350));
            throw new OperationCanceledException(stop);
        }

        // StructuredDiagnosticLogger owns a read/write handle and allows readers.
        // Probe without write sharing. An old status.json alone is not proof of life.
        private bool WriterIsActive()
        {
            var marker = new FileInfo(Path.Combine(_directory.FullName, "session.lock"));
            CheckFile(marker);
            try
            {
                using var released = marker.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return false;
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) == 32) // ERROR_SHARING_VIOLATION
            {
                using var shared = marker.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return true;
            }
        }

        private void Poll()
        {
            CheckDirectory();
            // Observe closure before the last read. The writer closes the stream
            // before releasing session.lock, so that read includes the final row.
            _following = WriterIsActive();
            var files = Parts();
            int current = files.FindIndex(f => f.Name == $"events-{_fileNumber:D6}.jsonl");
            Check(current >= 0, "Event log rotated past the reader. Start following earlier.");
            for (int i = current; i < files.Count; ++i)
            {
                var part = files[i];
                Check(part.Name == $"events-{_fileNumber:D6}.jsonl", "Missing intermediate event file.");
                CheckFile(part);
                bool last = i + 1 == files.Count;
                if (part.Length != _observedLength)
                {
                    // FileShare.Delete lets the logger rotate while this process is reading.
                    using var stream = part.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var length = stream.Length;
                    Check(length >= _observedLength && length <= 1048576, "Truncated or oversized event file.");
                    _observedLength = (int)length;
                    stream.Position = _offset;
                    byte[] appended = new byte[_observedLength - _offset];
                    stream.ReadExactly(appended);
                    // Decode complete rows only. A write may have split a UTF-8 character.
                    int complete = Array.LastIndexOf(appended, (byte)'\n') + 1;
                    if (complete > 0)
                    {
                        var text = new UTF8Encoding(false, true).GetString(appended, 0, complete);
                        Accept(_offset == 0 ? text.TrimStart('\uFEFF') : text);
                        _offset += complete;
                    }
                }
                if (last && _following) return;
                Check(_offset > 0 && _offset == _observedLength, "Incomplete event file at rotation or shutdown.");
                _fileNumber++;
                _offset = _observedLength = 0;
            }
        }
    }
}
