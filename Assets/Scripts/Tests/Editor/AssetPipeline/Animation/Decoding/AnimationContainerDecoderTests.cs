#nullable enable

using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

using Kern.AssetPipeline.Animation;
using Kern.AssetPipeline.Cache;

namespace Kern.Tests.AssetPipeline;

[TestFixture]
public sealed class AnimationContainerDecoderTests
{
    [Test]
    public void DetectType_PngData_ReturnsPNG()
    {
        byte[] pngHeader = new byte[] {
0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A
 };
        Assert.That(AnimationContainerDecoder.DetectType(pngHeader), Is.EqualTo(AnimationContainerDecoder.ContainerType.PNG));
    }

    [Test]
    public void DetectType_NullOrShort_ReturnsNone()
    {
        Assert.That(AnimationContainerDecoder.DetectType(null!), Is.EqualTo(AnimationContainerDecoder.ContainerType.None));
        Assert.That(AnimationContainerDecoder.DetectType(Array.Empty<byte>()), Is.EqualTo(AnimationContainerDecoder.ContainerType.None));
        Assert.That(AnimationContainerDecoder.DetectType(new byte[] { 0x89, 0x50 }), Is.EqualTo(AnimationContainerDecoder.ContainerType.None));
    }

    [TestCase("Visual/Effects/bz.png", 16, 480, 16, 32, 15, 30f)]
    [TestCase("Visual/Effects/death.png", 64, 2496, 64, 64, 39, 40f)]
    public void TryGetAnimationConfig_KnownAnimations_ReturnsExpectedValues(
        string filename,
        int width,
        int height,
        int expectedFrameWidth,
        int expectedFrameHeight,
        int expectedFrameCount,
        float expectedFPS)
    {
        bool success = AnimationContainerDecoder.TryGetAnimationConfig(
            filename,
            width,
            height,
            out int frameWidth,
            out int frameHeight,
            out int frameCount,
            out float fps);

        Assert.That(success, Is.True);
        Assert.That(frameWidth, Is.EqualTo(expectedFrameWidth));
        Assert.That(frameHeight, Is.EqualTo(expectedFrameHeight));
        Assert.That(frameCount, Is.EqualTo(expectedFrameCount));
        Assert.That(fps, Is.EqualTo(expectedFPS));
    }

    [Test]
    public void TryGetAnimationConfig_ArbitraryVerticalStrip_CalculatesSquareFrames()
    {
        bool success = AnimationContainerDecoder.TryGetAnimationConfig(
            "custom/effect",
            32,
            160,
            out int frameWidth,
            out int frameHeight,
            out int frameCount,
            out float fps);

        Assert.That(success, Is.True);
        Assert.That(frameWidth, Is.EqualTo(32));
        Assert.That(frameHeight, Is.EqualTo(32));
        Assert.That(frameCount, Is.EqualTo(5));
        Assert.That(fps, Is.EqualTo(5f));
    }

    [Test]
    public void TryGetAnimationConfig_SingleSquareFrame_ReturnsSingleFrame()
    {
        bool success = AnimationContainerDecoder.TryGetAnimationConfig(
            "custom/static",
            32,
            32,
            out int frameWidth,
            out int frameHeight,
            out int frameCount,
            out float fps);

        Assert.That(success, Is.True);
        Assert.That(frameWidth, Is.EqualTo(32));
        Assert.That(frameHeight, Is.EqualTo(32));
        Assert.That(frameCount, Is.EqualTo(1));
        Assert.That(fps, Is.EqualTo(0f));
    }

    [TestCase(0, 32)]
    [TestCase(32, 0)]
    [TestCase(-1, 32)]
    public void TryGetAnimationConfig_InvalidDimensions_ReturnsFalse(int width, int height)
    {
        bool success = AnimationContainerDecoder.TryGetAnimationConfig(
            "test",
            width,
            height,
            out _,
            out _,
            out _,
            out _);

        Assert.That(success, Is.False);
    }

    [Test]
    public void Decode_NullOrInvalidAtlas_ThrowsExpectedException()
    {
        Assert.Throws<ArgumentNullException>(() => AnimationContainerDecoder.Decode(null!, 32, 32, 1));

        Texture2D smallTexture = new(16, 16);
        try
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => AnimationContainerDecoder.Decode(smallTexture, 0, 32, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => AnimationContainerDecoder.Decode(smallTexture, 32, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => AnimationContainerDecoder.Decode(smallTexture, 32, 32, 0));
            Assert.Throws<InvalidDataException>(() => AnimationContainerDecoder.Decode(smallTexture, 32, 32, 1));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(smallTexture);
        }
    }

    [Test]
    public void Decode_ValidAtlas_ProducesCorrectSprites()
    {
        Texture2D texture = new(32, 96);
        try
        {
            Sprite[] sprites = AnimationContainerDecoder.Decode(texture, 32, 32, 3);
            Assert.That(sprites, Is.Not.Null);
            Assert.That(sprites.Length, Is.EqualTo(3));

            Assert.That(sprites[0].rect, Is.EqualTo(new Rect(0, 0, 32, 32)));
            Assert.That(sprites[1].rect, Is.EqualTo(new Rect(0, 32, 32, 32)));
            Assert.That(sprites[2].rect, Is.EqualTo(new Rect(0, 64, 32, 32)));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(texture);
        }
    }
}
