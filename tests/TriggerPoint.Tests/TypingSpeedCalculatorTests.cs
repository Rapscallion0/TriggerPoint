using System;
using System.Linq;
using TriggerPoint.Core.Services;
using Xunit;

namespace TriggerPoint.Tests;

public class TypingSpeedCalculatorTests
{
    [Fact]
    public void Calculate_ExactMatch_ComputesAccurateWpmAndFullAccuracy()
    {
        string target = new string('a', 300); // 60 standard 5-character words
        string typed = target;

        var result = TypingSpeedCalculator.Calculate(target, typed, TimeSpan.FromSeconds(60));

        Assert.Equal(60.0, result.GrossWpm);
        Assert.Equal(60.0, result.NetWpm);
        Assert.Equal(100.0, result.AccuracyPercent);
        Assert.Equal(300, result.CorrectCharacters);
        Assert.Equal(0, result.IncorrectCharacters);
        Assert.Equal(300, result.TotalTypedCharacters);
        Assert.Equal(300, result.TargetLength);
        Assert.Equal(60.0, result.ElapsedSeconds);
        Assert.True(result.IsCompleted);
        Assert.Equal(60, result.EffectiveWpm);
    }

    [Fact]
    public void Calculate_WithTypos_ReducesNetWpmAndAccuracy()
    {
        string target = new string('a', 250);
        // 225 correct + 25 wrong = 250 total in 60s -> Gross 50 WPM, Net 45 WPM, Accuracy 90%
        string typed = new string('a', 225) + new string('b', 25);

        var result = TypingSpeedCalculator.Calculate(target, typed, TimeSpan.FromSeconds(60));

        Assert.Equal(50.0, result.GrossWpm);
        Assert.Equal(45.0, result.NetWpm);
        Assert.Equal(90.0, result.AccuracyPercent);
        Assert.Equal(225, result.CorrectCharacters);
        Assert.Equal(25, result.IncorrectCharacters);
        Assert.True(result.IsCompleted);
        Assert.Equal(45, result.EffectiveWpm);
    }

    [Fact]
    public void Calculate_ZeroElapsedAndExtremeSpeeds_ClampsSafelyToValidBounds()
    {
        var zeroElapsed = TypingSpeedCalculator.Calculate("hello world", "hello", TimeSpan.Zero);
        Assert.Equal(0.0, zeroElapsed.GrossWpm);
        Assert.Equal(0.0, zeroElapsed.NetWpm);
        Assert.False(double.IsNaN(zeroElapsed.NetWpm));
        Assert.False(double.IsInfinity(zeroElapsed.NetWpm));
        Assert.Equal(TypingSpeedCalculator.MinWpm, zeroElapsed.EffectiveWpm);

        var negativeElapsed = TypingSpeedCalculator.Calculate("hello world", "hello", TimeSpan.FromSeconds(-3));
        Assert.Equal(0.0, negativeElapsed.ElapsedSeconds);
        Assert.Equal(0.0, negativeElapsed.NetWpm);
        Assert.Equal(TypingSpeedCalculator.MinWpm, negativeElapsed.EffectiveWpm);

        // 500 WPM (2500 correct chars in 60s) clamps to MaxWpm (200)
        string superFast = new string('x', 2500);
        var highResult = TypingSpeedCalculator.Calculate(superFast, superFast, TimeSpan.FromSeconds(60));
        Assert.Equal(500.0, highResult.NetWpm);
        Assert.Equal(TypingSpeedCalculator.MaxWpm, highResult.EffectiveWpm);

        // Very slow typing (~2 WPM) clamps to MinWpm (10)
        string ultraSlow = "abcdefghij"; // 10 chars in 60s = 2 WPM
        var lowResult = TypingSpeedCalculator.Calculate(ultraSlow, ultraSlow, TimeSpan.FromSeconds(60));
        Assert.Equal(2.0, lowResult.NetWpm);
        Assert.Equal(TypingSpeedCalculator.MinWpm, lowResult.EffectiveWpm);
    }

    [Fact]
    public void ClassifyCharacters_MarksCorrectIncorrectCurrentAndPending()
    {
        const string target = "hello";

        // Empty input: first character is Current, remaining are Pending
        var emptyStates = TypingSpeedCalculator.ClassifyCharacters(target, string.Empty);
        Assert.Equal(
            [
                TypingCharacterState.Current,
                TypingCharacterState.Pending,
                TypingCharacterState.Pending,
                TypingCharacterState.Pending,
                TypingCharacterState.Pending
            ],
            emptyStates);

        // Partial input with an error: "hx" against "hello"
        var partialStates = TypingSpeedCalculator.ClassifyCharacters(target, "hx");
        Assert.Equal(
            [
                TypingCharacterState.Correct,
                TypingCharacterState.Incorrect,
                TypingCharacterState.Current,
                TypingCharacterState.Pending,
                TypingCharacterState.Pending
            ],
            partialStates);

        // Completed exact match: all characters Correct
        var completeStates = TypingSpeedCalculator.ClassifyCharacters(target, "hello");
        Assert.All(completeStates, s => Assert.Equal(TypingCharacterState.Correct, s));
    }

    [Fact]
    public void Passages_ContainsMultipleValidPassagesAndCyclesWithoutImmediateRepeat()
    {
        Assert.True(TypingSpeedCalculator.Passages.Count >= 6);

        foreach (string passage in TypingSpeedCalculator.Passages)
        {
            Assert.False(string.IsNullOrWhiteSpace(passage));
            Assert.DoesNotContain('\n', passage);
            Assert.DoesNotContain('\r', passage);

            int wordCount = passage.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            Assert.InRange(wordCount, 35, 75);
        }

        for (int i = 0; i < TypingSpeedCalculator.Passages.Count; i++)
        {
            int next = TypingSpeedCalculator.GetNextPassageIndex(i);
            Assert.NotEqual(i, next);
            Assert.InRange(next, 0, TypingSpeedCalculator.Passages.Count - 1);
            Assert.False(string.IsNullOrWhiteSpace(TypingSpeedCalculator.GetPassage(next)));
        }

        Assert.Equal(0, TypingSpeedCalculator.GetNextPassageIndex(TypingSpeedCalculator.Passages.Count - 1));
    }
}
