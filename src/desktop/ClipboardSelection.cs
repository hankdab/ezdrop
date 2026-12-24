using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Ezdrop;

// One explicit paste. Copied files remain owned by their original application.
// Retain this instance until the selection is replaced or sending has stopped.
internal sealed class ClipboardSelection : IDisposable
{
    readonly object sync = new();
    string? screenshot;
    int revision;
    bool disposed;

    public Task<string[]> ReadAsync() => ReadAsync(Clipboard.GetDataObject);

    // Read the file list and bitmap from one clipboard snapshot. A separate
    // STA keeps delayed clipboard rendering and PNG encoding off the UI thread.
    internal Task<string[]> ReadAsync(Func<IDataObject?> read)
    {
        var result = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        int owner;
        lock (sync) {
            if (disposed) return Task.FromException<string[]>(new IOException("粘贴已取消。"));
            owner = ++revision;
        }
        var worker = new Thread(() => {
            string? temporary = null;
            try {
                var data = read();
                string[] paths;
                if (data != null && data.TryGetData<string[]>(DataFormats.FileDrop, false, out var files)) {
                    if (files.Length is < 1 or > 100 || files.Any(p => !Path.IsPathFullyQualified(p)))
                        throw new IOException("请复制 1～100 个本地文件后再粘贴。");
                    paths = files.ToArray();
                } else if (data != null && data.TryGetData<Bitmap>(DataFormats.Bitmap, true, out var bitmap)) {
                    using (bitmap) {
                        if ((long)bitmap.Width * bitmap.Height > 40_000_000 || bitmap.Width > 32767 || bitmap.Height > 32767)
                            throw new IOException("截图过大，请先保存为文件，再选择发送。");
                        lock (sync) {
                            if (revision != owner) throw new IOException("粘贴已取消。");
                        }
                        temporary = SaveScreenshot(bitmap);
                        paths = [temporary];
                    }
                } else {
                    throw new IOException("请先复制文件或截图，再按 Ctrl + V。");
                }
                lock (sync) {
                    if (revision != owner) throw new IOException("粘贴已取消。");
                    (temporary, screenshot) = (screenshot, temporary);
                    result.TrySetResult(paths);
                }
            } catch (ExternalException e) {
                result.TrySetException(new IOException("剪贴板暂时无法读取，请重新复制后粘贴。", e));
            } catch (Exception e) {
                result.TrySetException(e is IOException ? e : new IOException("粘贴失败，请重新复制或直接选择文件。", e));
            } finally {
                if (temporary != null) _ = RemoveAsync(temporary);
            }
        }) { IsBackground = true, Name = "ezdrop paste" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return result.Task;
    }

    static string SaveScreenshot(Bitmap bitmap)
    {
        DirectoryInfo? folder = null;
        string? created = null;
        try {
            folder = Directory.CreateTempSubdirectory("ezdrop-");
            string path = Path.Combine(folder.FullName, $"截图-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            created = path;
            bitmap.Save(file, ImageFormat.Png);
            return path;
        } catch (Exception e) {
            if (created != null) _ = RemoveAsync(created);
            else if (folder != null) RemoveFolder(folder.FullName);
            throw new IOException("截图保存失败，请检查临时目录和可用空间。", e);
        }
    }

    // A thumbnail reader or the sender may briefly retain a file handle.
    // Only remove the exact file we created, then its directory if empty.
    static async Task RemoveAsync(string path)
    {
        for (int i = 0; i < 6; i++) {
            try {
                File.Delete(path);
                RemoveFolder(Path.GetDirectoryName(path)!);
                return;
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                if (i < 5) await Task.Delay(100 << i).ConfigureAwait(false);
            }
        }
    }

    static void RemoveFolder(string directory)
    {
        try { Directory.Delete(directory, recursive: false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Clear()
    {
        string? old;
        lock (sync) {
            revision++;
            old = screenshot;
            screenshot = null;
        }
        if (old != null) _ = RemoveAsync(old);
    }

    public void Dispose()
    {
        lock (sync) disposed = true;
        Clear();
    }
}
