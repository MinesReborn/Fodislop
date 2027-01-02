#nullable enable

using Kern.Update;
using NUnit.Framework;

namespace Kern.Tests.Update;

public sealed class TransferSpeedTests
{
    [Test]
    public void ConstantRate_ConvergesToIt()
    {
        var speed = new TransferSpeed();

        // 2 МБ/с: по 200 КБ каждые 0,1 с.
        for (int tick = 0; tick <= 50; tick++)
        {
            speed.Sample(tick * 200_000L, tick * 0.1d);
        }

        Assert.That(speed.BytesPerSecond, Is.EqualTo(2_000_000d).Within(1d));
    }

    [Test]
    public void FirstSample_OnlyPrimesNoRate()
    {
        var speed = new TransferSpeed();

        speed.Sample(5_000_000L, 1d);

        Assert.That(speed.BytesPerSecond, Is.EqualTo(0d));
    }

    [Test]
    public void SampleInTheSameInstant_IsIgnored()
    {
        var speed = new TransferSpeed();
        speed.Sample(0, 1d);

        speed.Sample(1_000L, 1d);

        Assert.That(speed.BytesPerSecond, Is.EqualTo(0d));
    }

    [Test]
    public void CounterGoesBackwards_NewTransferIsMeasuredFromZero()
    {
        var speed = new TransferSpeed();
        speed.Sample(0, 0d);
        speed.Sample(10_000_000L, 1d);
        Assume.That(speed.BytesPerSecond, Is.EqualTo(10_000_000d));

        // Другая закачка или счётчик по новому плану: оценка прежней скорости не должна завышать новую.
        speed.Sample(1_000L, 2d);

        Assert.That(speed.BytesPerSecond, Is.EqualTo(1_000d));
    }

    [Test]
    public void RateChange_IsSmoothedNotJumped()
    {
        var speed = new TransferSpeed();
        speed.Sample(0, 0d);
        speed.Sample(10_000_000L, 1d);

        // Резко упало до 0: одна точка тянет оценку вниз не целиком.
        speed.Sample(10_000_000L, 2d);

        Assert.That(speed.BytesPerSecond, Is.GreaterThan(0d).And.LessThan(10_000_000d));
    }

    [Test]
    public void Reset_ForgetsPreviousTransfer()
    {
        var speed = new TransferSpeed();
        speed.Sample(0, 0d);
        speed.Sample(10_000_000L, 1d);

        speed.Reset();
        speed.Sample(10_000_000L, 1d);
        speed.Sample(10_000_000L, 2d);

        Assert.That(speed.BytesPerSecond, Is.EqualTo(0d));
    }

    [Test]
    public void NowSeconds_IsMonotonic()
    {
        double first = TransferSpeed.NowSeconds;
        double second = TransferSpeed.NowSeconds;

        Assert.That(second, Is.GreaterThanOrEqualTo(first));
    }
}
