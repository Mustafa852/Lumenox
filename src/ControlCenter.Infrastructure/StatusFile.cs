using System.Text.Json;
using ControlCenter.Core;

namespace ControlCenter.Infrastructure;

/// <summary>How the elevated helper tells the window how far it is: a small file only the helper can write.</summary>
internal static class StatusFile
{
    public static T? Read<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            // The helper replaces this file while it is being read.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Write<T>(string path, T status, bool isFinal)
    {
        var text = JsonSerializer.Serialize(status);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                AtomicFile.WriteAllText(path, text);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The window may be reading it right now. A lost step on the way does not matter, the result does.
                if (attempt == 10)
                {
                    if (isFinal)
                    {
                        throw;
                    }

                    return;
                }

                Thread.Sleep(100);
            }
        }
    }
}
