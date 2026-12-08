using System;
using System.Collections.Generic;

namespace TriggerPoint.Core.Services;

public enum TypingCharacterState
{
    Pending,
    Current,
    Correct,
    Incorrect
}

public sealed record TypingSpeedResult(
    double NetWpm,
    double GrossWpm,
    double AccuracyPercent,
    int CorrectCharacters,
    int IncorrectCharacters,
    int TotalTypedCharacters,
    int TargetLength,
    double ElapsedSeconds,
    bool IsCompleted,
    int EffectiveWpm);

public static class TypingSpeedCalculator
{
    public const int MinWpm = 10;
    public const int MaxWpm = 200;

    public static IReadOnlyList<string> Passages { get; } =
    [
        "Technology works best when the tools around you fade into the background and let you focus on meaningful work. Automating small repetitive tasks saves just a few seconds at a time, yet across weeks and months those quiet improvements add up to hours of reclaimed attention every single week.",
        "Clear documentation helps teams move faster without constant meetings or guesswork. When every system explains its purpose and expected behavior in plain language, new contributors can understand the whole workflow quickly, spot edge cases early, and make thoughtful changes with much greater confidence.",
        "Good keyboard habits reduce physical strain and keep your momentum steady through long afternoons. Instead of jumping back and forth between menus and dialogs, keeping common actions within easy reach lets you finish routine writing, formatting, and navigation without breaking your train of thought.",
        "Morning light filtered through the tall kitchen windows while a fresh pot of coffee slowly finished brewing on the counter. Before checking messages or opening the calendar, taking ten quiet minutes to review priorities makes the entire day feel calmer, sharper, and far more intentional.",
        "Small creative habits grow stronger when practiced consistently rather than in rare bursts of energy. Writing a short note, sketching a rough layout, or cleaning up one messy corner each afternoon keeps steady progress moving forward even on the busiest days of the season.",
        "Reliable software earns trust through predictable details rather than flashy features. Fast startup times, crisp layouts, sensible defaults, and clear feedback messages all work together to respect your time and make everyday computer work feel smooth, calm, and truly dependable every day.",
        "Planning a short weekend trip feels effortless when everything important fits inside a single compact backpack. Packing only versatile layers, a sturdy bottle of water, and a dependable pair of walking shoes leaves plenty of room to explore new neighborhoods without worrying about heavy luggage.",
        "Careful testing turns fragile ideas into dependable systems that hold up under real pressure. Checking boundary values, verifying empty inputs, and watching how components behave together catches subtle mistakes long before anyone ever notices a problem during their regular daily work."
    ];

    public static int GetNextPassageIndex(int currentIndex)
    {
        if (Passages.Count <= 1) return 0;
        if (currentIndex < 0) return 0;
        return (currentIndex + 1) % Passages.Count;
    }

    public static string GetPassage(int index)
    {
        if (Passages.Count == 0) return string.Empty;
        int safeIndex = ((index % Passages.Count) + Passages.Count) % Passages.Count;
        return Passages[safeIndex];
    }

    public static TypingSpeedResult Calculate(string? targetText, string? typedText, TimeSpan elapsed)
    {
        string target = targetText ?? string.Empty;
        string typed = typedText ?? string.Empty;

        int correct = 0;
        int incorrect = 0;
        for (int i = 0; i < typed.Length; i++)
        {
            if (i < target.Length && typed[i] == target[i])
            {
                correct++;
            }
            else
            {
                incorrect++;
            }
        }

        int totalTyped = typed.Length;
        double accuracy = totalTyped == 0
            ? 100.0
            : Math.Round((correct / (double)totalTyped) * 100.0, 1);

        bool isCompleted = target.Length > 0 && typed.Length >= target.Length;
        double elapsedSeconds = elapsed > TimeSpan.Zero ? elapsed.TotalSeconds : 0.0;

        double grossWpm = 0.0;
        double netWpm = 0.0;
        if (elapsed > TimeSpan.Zero && totalTyped > 0)
        {
            double minutes = elapsedSeconds / 60.0;
            grossWpm = Math.Round((totalTyped / 5.0) / minutes, 1);
            netWpm = Math.Round((correct / 5.0) / minutes, 1);
        }

        int effectiveWpm = Math.Clamp((int)Math.Round(netWpm), MinWpm, MaxWpm);

        return new TypingSpeedResult(
            netWpm,
            grossWpm,
            accuracy,
            correct,
            incorrect,
            totalTyped,
            target.Length,
            Math.Round(elapsedSeconds, 1),
            isCompleted,
            effectiveWpm);
    }

    public static TypingCharacterState[] ClassifyCharacters(string? targetText, string? typedText)
    {
        string target = targetText ?? string.Empty;
        string typed = typedText ?? string.Empty;

        var states = new TypingCharacterState[target.Length];
        for (int i = 0; i < target.Length; i++)
        {
            if (i < typed.Length)
            {
                states[i] = typed[i] == target[i]
                    ? TypingCharacterState.Correct
                    : TypingCharacterState.Incorrect;
            }
            else if (i == typed.Length)
            {
                states[i] = TypingCharacterState.Current;
            }
            else
            {
                states[i] = TypingCharacterState.Pending;
            }
        }

        return states;
    }
}
