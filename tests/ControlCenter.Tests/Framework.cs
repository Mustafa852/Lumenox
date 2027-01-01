using System.Globalization;
using System.Reflection;

namespace ControlCenter.Tests;

/// <summary>A tiny runner so the tests need no packages: <c>dotnet run --project tests/ControlCenter.Tests</c>.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class TestAttribute : Attribute;

internal static class Program
{
    /// <param name="args">Part of a test name. "--culture en-US" runs as on a computer with that number format, such as GitHub's.</param>
    private static async Task<int> Main(string[] args)
    {
        if (args is ["--culture", var culture, ..])
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            args = args[2..];
        }

        var tests = Assembly.GetExecutingAssembly().GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public))
            .Where(method => method.GetCustomAttribute<TestAttribute>() is not null)
            .Where(method => args.Length == 0 || $"{method.DeclaringType!.Name}.{method.Name}".Contains(args[0], StringComparison.OrdinalIgnoreCase))
            .OrderBy(method => method.DeclaringType!.Name).ThenBy(method => method.Name)
            .ToArray();

        var failed = 0;
        foreach (var method in tests)
        {
            var name = $"{method.DeclaringType!.Name}.{method.Name}";
            var instance = Activator.CreateInstance(method.DeclaringType)!;
            try
            {
                if (method.Invoke(instance, null) is Task task)
                {
                    await task.WaitAsync(TimeSpan.FromSeconds(30));
                }

                Console.WriteLine($"  ok    {name}");
            }
            catch (Exception exception)
            {
                failed++;
                var cause = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
                Console.WriteLine($"  FAIL  {name}\n        {cause.GetType().Name}: {cause.Message}\n{cause.StackTrace}");
            }
            finally
            {
                (instance as IDisposable)?.Dispose();
            }
        }

        Console.WriteLine($"\n{tests.Length - failed}/{tests.Length} tests passed.");
        return failed == 0 && tests.Length > 0 ? 0 : 1;
    }
}

internal static class Assert
{
    public static void True(bool condition, string what = "expected true")
    {
        if (!condition)
        {
            throw new InvalidOperationException(what);
        }
    }

    public static void False(bool condition, string what = "expected false") => True(!condition, what);

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"expected <{expected}> but was <{actual}>");
        }
    }

    public static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        var left = expected.ToArray();
        var right = actual.ToArray();
        True(left.SequenceEqual(right), $"expected [{string.Join(", ", left)}] but was [{string.Join(", ", right)}]");
    }

    public static async Task ThrowsAsync<T>(Func<Task> action)
        where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException($"expected {typeof(T).Name}");
    }
}

/// <summary>A folder that disappears with the test.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lumenox-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string relative, string contents = "x", TimeSpan? age = null)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, contents);
        if (age is { } old)
        {
            System.IO.File.SetLastWriteTimeUtc(full, DateTime.UtcNow - old);
        }

        return full;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
