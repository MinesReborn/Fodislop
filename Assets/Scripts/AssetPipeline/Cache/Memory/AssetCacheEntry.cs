#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Kern.Core;
using UnityEngine;

namespace Kern.AssetPipeline.Cache;

internal sealed class AssetCacheEntry
{
    private readonly object _lock = new();
    private readonly string _filename;
    private readonly AssetCache _cache;

    // ── Raw bytes ──
    private byte[]? _bytes;
    private TaskCompletionSource<byte[]?>? _bytesPromise;

    // ── Derived formats (lazy, computed on first request) ──
    private Texture2D? _texture;
    private TaskCompletionSource<Texture2D?>? _texturePromise;

    private AudioClip? _audio;
    private TaskCompletionSource<AudioClip?>? _audioPromise;
    private bool _wavWarningLogged;

    private Sprite[]? _sprites;
    private TaskCompletionSource<Sprite[]?>? _spritePromise;

    // Stored alongside sprites for AnimatedSpriteData lookups
    private float _spriteFPS;
    private int _spriteFrameHeight;
    private int _spriteFrameCount;
    private SpriteEmissionFrame[] _spriteEmission = Array.Empty<SpriteEmissionFrame>();

    internal AssetCacheEntry(string filename, AssetCache cache)
    {
        _filename = filename;
        _cache = cache;
    }

    internal void ReleaseAllReferences()
    {
        lock (_lock)
        {
            ReleaseDecodedUnlocked();
            _bytes = null;
        }
    }

    internal void ReleaseDecodedReference()
    {
        lock (_lock)
        {
            ReleaseDecodedUnlocked();
        }
    }

    private void ReleaseDecodedUnlocked()
    {
        _texture = null;
        _sprites = null;
        _audio = null;
        _spriteFPS = 0f;
        _spriteFrameHeight = 0;
        _spriteFrameCount = 0;
        _spriteEmission = Array.Empty<SpriteEmissionFrame>();
    }

    internal long EstimateDecodedBytes()
    {
        lock (_lock)
        {
            HashSet<Texture2D> textures = new();
            if (_texture != null)
            {
                textures.Add(_texture);
            }

            if (_sprites != null)
            {
                for (int i = 0; i < _sprites.Length; i++)
                {
                    if (_sprites[i] != null && _sprites[i].texture != null)
                    {
                        textures.Add(_sprites[i].texture);
                    }
                }
            }

            long total = 0;
            foreach (var texture in textures)
            {
                total += (long)texture.width * texture.height * 4;
            }

            return total + _spriteEmission.Length * 24L;
        }
    }

    // Одна запись — одна загрузка на формат. Её начинает первый пришедший ожидающий, но принадлежит она записи:
    // загрузка идёт до конца и заполняет запись, даже если тот уже не ждёт. Токенов ожидающих загрузка поэтому
    // не видит — только токен supervisor'а, под которым идёт, — а каждый ожидающий ждёт промис под своим.
    private UniTask<T?> GetOrCreateAsync<T>(
        Func<T?> getCached,
        ref TaskCompletionSource<T?>? promise,
        Func<CancellationToken, UniTask> load,
        CancellationToken ct)
        where T : class
    {
        TaskCompletionSource<T?> pending;
        bool startLoad = false;
        lock (_lock)
        {
            // Read the cache while holding the same lock used by the decode
            // completion path. Passing the field value into this method
            // evaluates it before the lock and can observe a stale null,
            // starting a second decode after the first one has completed.
            T? cached = getCached();
            if (cached != null)
            {
                return UniTask.FromResult<T?>(cached);
            }

            if (promise != null)
            {
                pending = promise;
            }
            else
            {
                startLoad = true;
                pending = promise = new TaskCompletionSource<T?>();
            }
        }

        if (startLoad)
        {
            Exception? notStarted = _cache.TryStartLoad(_filename, load);
            if (notStarted != null)
            {
                FailPromise(ref promise, notStarted);
            }
        }

        // Отмена уводит только этого ожидающего: промис, загрузку и остальных ожидающих она не трогает.
        return pending.Task.AsUniTask().AttachExternalCancellation(ct);
    }

    private void FailPromise<T>(ref TaskCompletionSource<T?>? promise, Exception ex)
        where T : class
    {
        ReleaseRawBytes();
        TaskCompletionSource<T?>? pending;
        lock (_lock)
        {
            pending = promise;
            promise = null;
        }

        // Промис открепляется до завершения: продолжение ожидающего может сработать тут же и, зайдя в эту запись
        // снова, должно увидеть свободную запись, а не уже проваленный промис
        pending?.TrySetException(ex);
    }

    // ct — как долго этот ожидающий ждёт результат; на саму загрузку он не влияет.
    public UniTask<byte[]?> GetBytesAsync(CancellationToken ct) =>
        GetOrCreateAsync(() => _bytes, ref _bytesPromise, LoadBytes, ct);

    public UniTask<Texture2D?> GetTextureAsync(CancellationToken ct) =>
        GetOrCreateAsync(() => _texture, ref _texturePromise, DecodeTexture, ct);

    public UniTask<AudioClip?> GetAudioAsync(CancellationToken ct) =>
        GetOrCreateAsync(() => _audio, ref _audioPromise, DecodeAudio, ct);

    public UniTask<Sprite[]?> GetSpritesAsync(CancellationToken ct) =>
        GetOrCreateAsync(() => _sprites, ref _spritePromise, DecodeSprites, ct);

    public async UniTask<AnimatedSpriteData> GetAnimatedSpritesAsync(CancellationToken ct)
    {
        var frames = await GetSpritesAsync(ct);
        if (frames == null)
        {
            throw new InvalidOperationException("Sprite frames were not decoded (null).");
        }

        lock (_lock)
        {
            return new AnimatedSpriteData(frames, _spriteFPS, _spriteFrameHeight, _spriteEmission);
        }
    }

    // Загрузка ничего не возвращает тому, кто её запустил: результат и отказ уходят ожидающим через промис.
    // Поэтому она и не бросает — supervisor, под которым она идёт, принял бы это за сбой операции.
    private async UniTask LoadBytes(CancellationToken ct)
    {
        try
        {
            byte[]? bytes = await _cache.LoadBytesAsync(_filename, ct);
            TaskCompletionSource<byte[]?>? promise;
            lock (_lock)
            {
                _bytes = bytes;
                promise = _bytesPromise;
                _bytesPromise = null;
            }

            if (bytes != null && bytes.Length > 0)
            {
                _cache.TrackAccess(_filename, bytes.Length);
            }

            promise?.TrySetResult(bytes);
        }
        catch (Exception ex)
        {
            FailPromise(ref _bytesPromise, ex);
        }
    }


    private async UniTask DecodeTexture(CancellationToken ct)
    {
        try
        {
            var bytes = await GetBytesAsync(ct);
            if (bytes == null || bytes.Length == 0)
            {
                throw new InvalidOperationException($"Empty or null bytes for texture '{_filename}'.");
            }

            await UniTask.SwitchToMainThread();

            var decoded = AssetCacheDecoder.DecodeTexture(bytes, _filename);

            TaskCompletionSource<Texture2D?>? texPromise;
            lock (_lock)
            {
                _texture = decoded.Texture;
                _spriteFPS = decoded.FPS;
                _spriteFrameHeight = decoded.FrameHeight;
                _spriteFrameCount = decoded.FrameCount;
                _spriteEmission = decoded.FrameEmission;
                texPromise = _texturePromise;
                _texturePromise = null;
            }

            _cache.TrackDecoded(_filename, EstimateDecodedBytes());
            texPromise?.TrySetResult(decoded.Texture);
            ReleaseRawBytes();
        }
        catch (Exception ex)
        {
            FailTexture(ex);
        }
    }

    private void FailTexture(Exception ex) => FailPromise(ref _texturePromise, ex);

    private async UniTask DecodeAudio(CancellationToken ct)
    {
        try
        {
            var bytes = await GetBytesAsync(ct);
            if (bytes == null || bytes.Length == 0)
            {
                throw new InvalidOperationException($"Empty or null bytes for audio '{_filename}'.");
            }

            if (!_wavWarningLogged)
            {
                Debug.LogWarning(
                    $"[AssetCache] WAV decoding is unsupported for '{_filename}'; request will fail.");
                _wavWarningLogged = true;
            }

            throw new NotSupportedException($"WAV decoding is not supported for '{_filename}'.");
        }
        catch (Exception ex)
        {
            FailAudio(ex);
        }
    }

    private void FailAudio(Exception ex) => FailPromise(ref _audioPromise, ex);

    private async UniTask DecodeSprites(CancellationToken ct)
    {
        try
        {
            Texture2D? cachedAnimationTexture;
            float cachedFPS;
            int cachedFrameHeight;
            int cachedFrameCount;
            TaskCompletionSource<Sprite[]?>? cachedSpritePromise;
            lock (_lock)
            {
                cachedAnimationTexture = _texture;
                cachedFPS = _spriteFPS;
                cachedFrameHeight = _spriteFrameHeight;
                cachedFrameCount = _spriteFrameCount;
                cachedSpritePromise = _spritePromise;
            }

            if (cachedAnimationTexture != null && cachedFrameHeight > 0)
            {
                Sprite[] cachedSprites = AssetCacheDecoder.SliceAnimationFromTexture(
                    cachedAnimationTexture,
                    cachedFrameHeight,
                    cachedFrameCount,
                    _filename);
                lock (_lock)
                {
                    _sprites = cachedSprites;
                    _spriteFPS = cachedFPS;
                    _spriteFrameCount = cachedFrameCount > 0
                        ? cachedFrameCount
                        : Mathf.Max(1, cachedAnimationTexture.height / cachedFrameHeight);
                    _spritePromise = null;
                }

                _cache.TrackDecoded(_filename, EstimateDecodedBytes());
                cachedSpritePromise?.TrySetResult(cachedSprites);
                return;
            }

            var bytes = await GetBytesAsync(ct);
            if (bytes == null || bytes.Length == 0)
            {
                throw new InvalidOperationException($"Empty or null bytes for sprites '{_filename}'.");
            }

            await UniTask.SwitchToMainThread();

            var anim = AssetCacheDecoder.DecodeAnimationSprites(bytes, _filename);

            TaskCompletionSource<Sprite[]?>? spritePromise;
            lock (_lock)
            {
                _sprites = anim.Sprites;
                _spriteFPS = anim.FPS;
                _spriteFrameHeight = anim.FrameHeight;
                _spriteFrameCount = anim.FrameCount;
                _spriteEmission = anim.FrameEmission;
                _texture = anim.Atlas;
                spritePromise = _spritePromise;
                _spritePromise = null;
            }

            _cache.TrackDecoded(_filename, EstimateDecodedBytes());
            spritePromise?.TrySetResult(anim.Sprites);
            ReleaseRawBytes();
        }
        catch (Exception ex)
        {
            FailSprites(ex);
        }
    }

    private void FailSprites(Exception ex) => FailPromise(ref _spritePromise, ex);

    internal void ReleaseRawBytes()
    {
        lock (_lock)
        {
            if (_bytes == null)
            {
                return;
            }

            _bytes = null;
        }

        _cache.RemoveTrackedSize(_filename);
    }
}
