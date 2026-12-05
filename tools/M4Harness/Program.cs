return args switch
{
    ["api", var root, var fixtures] => await EvaluationApi.RunAsync(root, fixtures),
    ["tests", var report] => await EvaluationTests.RunAsync(report),
    _ => throw new ArgumentException("Use api <isolated root> <fixture root> or tests <report path>.")
};
