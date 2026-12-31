using System.Reflection;
using Dalamud.Plugin.Services;
using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class TextureTranslationTests
{
    /// <summary>
    /// Dalamud's GameConfig blocks its caller until a task of the framework thread has prepared it.
    /// Asked from that thread before then, the game never finishes starting.
    /// </summary>
    [Fact]
    public async Task The_resolution_is_never_asked_on_the_framework_thread()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var config = Proxy.Of<IGameConfig>((_, arguments) =>
        {
            arguments![1] = 1u;
            asked.TrySetResult();
            return true;
        });
        var framework = Proxy.Of<IFramework>((method, _) => throw new InvalidOperationException("Framework used: " + method.Name));
        var log = Proxy.Of<IPluginLog>((_, _) => null);
        var dalamud = new DalamudServices(null!, null!, log, null!, framework, null!, null!, null!, null!, null!, null!, null!, null!, null!, config);
        var directory = Path.Combine(Path.GetTempPath(), "texture-translation-" + Guid.NewGuid().ToString("N"));

        // Every category starts off: nothing is downloaded.
        await using var translation = new TextureTranslation(dalamud, directory);
        translation.Refresh(new SpanishTextures(directory, _ => null));

        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    /// <summary>A Dalamud service that answers every call with one function.</summary>
    public class Proxy : DispatchProxy
    {
        private Func<MethodInfo, object?[]?, object?> _answer = null!;

        public static T Of<T>(Func<MethodInfo, object?[]?, object?> answer)
            where T : class
        {
            var proxy = Create<T, Proxy>();
            ((Proxy)(object)proxy)._answer = answer;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => _answer(targetMethod!, args);
    }
}
