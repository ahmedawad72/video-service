using System.Text.Json;
using VideoService.IntegrationTests;
using Xunit.Abstractions;
using Xunit.Sdk;

internal static class EvaluationTests
{
    internal static async Task<int> RunAsync(string reportPath)
    {
        var assembly = typeof(SetupTests).Assembly;
        var options = new Options();
        options.SetValue("xunit.execution.DisableParallelization", true);
        using var framework = new XunitTestFramework(new Sink(_ => true));
        using var discovery = framework.GetDiscoverer(new ReflectionAssemblyInfo(assembly));
        var discovered = new List<ITestCase>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        discovery.Find(includeSourceInformation: false, new Sink(message =>
        {
            if (message is ITestCaseDiscoveryMessage test) discovered.Add(test.TestCase);
            if (message is IDiscoveryCompleteMessage) ready.TrySetResult();
            return true;
        }), options);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // حالة منفصلة تختبر TCP الحقيقي وتظل ضمن مسار VSTest المعتاد.
        var skipped = discovered.Where(test => test.TestMethod.TestClass.Class.Name == typeof(M3ProcessTests).FullName).ToArray();
        var executed = discovered.Except(skipped).ToArray();
        if (executed.Length == 0) throw new InvalidOperationException("xUnit did not discover any cases.");
        using var executor = framework.GetExecutor(assembly.GetName());
        var finished = new TaskCompletionSource<ITestAssemblyFinished>(TaskCreationOptions.RunContinuationsAsynchronously);
        var results = new List<object>();
        executor.RunTests(executed, new Sink(message =>
        {
            if (message is ITestResultMessage result)
            {
                var failure = result as ITestFailed;
                var state = result is ITestPassed ? "passed" : result is ITestSkipped ? "skipped" : "failed";
                if (failure is not null) Console.Error.WriteLine(result.Test.DisplayName + ": " + string.Join("\n", failure.Messages));
                results.Add(new { name = result.Test.DisplayName, state, seconds = result.ExecutionTime, errors = failure?.Messages });
            }
            if (message is ITestAssemblyFinished summary) finished.TrySetResult(summary);
            return true;
        }), options);
        var summary = await finished.Task.WaitAsync(TimeSpan.FromMinutes(10));
        var passed = summary.TestsRun - summary.TestsFailed - summary.TestsSkipped;
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(new
        {
            runner = "xUnit v2 in-process",
            passed,
            failed = summary.TestsFailed,
            skipped = summary.TestsSkipped + skipped.Length,
            requiresTcp = skipped.Select(test => test.DisplayName),
            results
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"xUnit in-process: {passed} passed, {summary.TestsFailed} failed, {summary.TestsSkipped + skipped.Length} skipped.");
        return summary.TestsFailed == 0 ? 0 : 1;
    }

    private sealed class Sink(Func<IMessageSinkMessage, bool> notify) : Xunit.LongLivedMarshalByRefObject, IMessageSink
    {
        public bool OnMessage(IMessageSinkMessage message) => notify(message);
    }

    private sealed class Options : ITestFrameworkDiscoveryOptions, ITestFrameworkExecutionOptions
    {
        private readonly Dictionary<string, object?> values = [];
        public TValue GetValue<TValue>(string name) => values.TryGetValue(name, out var value) ? (TValue)value! : default!;
        public void SetValue<TValue>(string name, TValue value) => values[name] = value;
    }
}
