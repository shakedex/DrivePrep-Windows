using System.Diagnostics;

namespace PrepKit;

/// <summary>
/// Runs queries that may never return, because an unresponsive drive blocks its caller. One without an answer in time stays open and isn't asked
/// again until it was answered, so the wait comes once and nothing piles up.
/// </summary>
sealed class Patient<T>(TimeSpan patience)
{
    sealed record Question(Task<T> Answer, long Since);

    readonly Dictionary<string, Question> open = new(StringComparer.OrdinalIgnoreCase);

    /// <returns>Whether there was an answer in time, and the answer.</returns>
    public async Task<(bool InTime, T? Value)> Ask(string about, Func<T> question)
    {
        Question mine;
        lock (open)
        {
            // An answer that came too late is old by now.
            if (!open.TryGetValue(about, out var before) || (before.Answer.IsCompleted && Left(before) <= TimeSpan.Zero))
                open[about] = before = new(Task.Factory.StartNew(question, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default), Stopwatch.GetTimestamp());
            mine = before;
        }
        var left = Left(mine);
        if (!mine.Answer.IsCompleted) await Task.WhenAny(mine.Answer, Task.Delay(left > TimeSpan.Zero ? left : TimeSpan.Zero));
        if (!mine.Answer.IsCompleted) return (false, default);
        lock (open) if (open.TryGetValue(about, out var now) && now == mine) open.Remove(about);
        return (true, await mine.Answer);
    }

    TimeSpan Left(Question question) => patience - Stopwatch.GetElapsedTime(question.Since);
}
