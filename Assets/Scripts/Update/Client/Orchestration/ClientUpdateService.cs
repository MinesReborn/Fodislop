#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Kern.Core;
using Kern.Core.Interfaces;
using Kern.Core.Lifecycle;
using Kern.Core.Localization;
using MinesServer.Data;
using UnityEngine;
using VContainer.Unity;

namespace Kern.Update;

// Самообновление клиента. Сервер называет актуальную и минимальную версии;
// клиент скачивает релиз с сервера раздачи, проверяет подпись манифеста и
// хеши файлов и складывает новую версию рядом со старой
// (versions/<номер>.downloading, затем — versions/<номер>). Переключение
// установки — атомарная запись «current»; рабочие файлы не меняются, поэтому
// клиенту не нужен помощник после выхода. Перезапускает установку лаунчер.
//
// Клиент ниже минимума обновляется обязательно: экран заблокирован, по готовности
// клиент перезапускается. Необязательное обновление не качает само — меню
// предлагает кнопку, по ней открывается окно с прогрессом; скачанный релиз
// ставится по «Перезапустить» или при выходе.
public sealed class ClientUpdateService : IStartable, IDisposable, IClientUpdateController
{
    private const string BootOperation = "client_update_boot";
    private const string RunOperation = "client_update";
    private const string ConfirmOperation = "client_update_confirm";
    private const long FreeSpaceMarginBytes = 64L * 1024 * 1024;
    private const int ProgressTickMilliseconds = 100;

    private static readonly ClientUpdateAction[] s_noActions = Array.Empty<ClientUpdateAction>();
    private static readonly TimeSpan s_confirmDelay = TimeSpan.FromSeconds(30);

    private enum State
    {
        Idle,
        Downloading,
        Ready,
        Applying,
        Failed,
    }

    private readonly INetworkService _network;
    private readonly IAsyncOperationSupervisor _operations;
    private readonly ILocalizationService _localization;
    private readonly IClientUpdatePresenter _presenter;
    private readonly ClientUpdateReporter _reporter;
    private readonly ReleaseDownloader _downloader = new();
    private readonly TransferSpeed _speed = new();

    // null — игра запущена не из versions/<номер>/: такая сборка себя не обновляет.
    private ReleaseStore? _store;
    private ReleaseFetcher? _fetcher;
    private int _version;
    private CancellationTokenSource? _run;
    private State _state;
    private int _targetVersion;
    private int _minimumVersion;
    private bool _mandatory;
    private string _baseUrl = string.Empty;
    private ClientReleaseManifest? _manifest;

    // Версия, на которую установка переключилась в прошлый раз, ещё не подтверждена: прежняя живёт.
    private bool _unconfirmed;

    public ClientUpdateService(
        INetworkService network,
        IAsyncOperationSupervisor operations,
        ILocalizationService localization,
        IClientUpdatePresenter presenter)
    {
        _network = network;
        _operations = operations;
        _localization = localization;
        _presenter = presenter;
        _reporter = new ClientUpdateReporter(network);
    }

    public event Action? Changed;

    public ClientUpdateStatus Status => _state switch
    {
        State.Downloading => ClientUpdateStatus.Downloading,
        State.Ready => ClientUpdateStatus.Ready,
        State.Applying => ClientUpdateStatus.Applying,
        State.Failed => ClientUpdateStatus.Failed,
        _ => _targetVersion > 0 ? ClientUpdateStatus.Available : ClientUpdateStatus.UpToDate,
    };

    public int TargetVersion => _targetVersion;

    public void Start()
    {
        Application.quitting += OnQuitting;
        if (ClientReleasePlatformId.Current.Length == 0 || UpdatePaths.Layout is not { } layout)
        {
            return;
        }

        _store = new ReleaseStore(layout.Root);
        _version = layout.Version;
        _fetcher = new ReleaseFetcher(_downloader, _store);
        _operations.Run(BootOperation, BootAsync);
    }

    public void Dispose()
    {
        Application.quitting -= OnQuitting;
        _run?.Cancel();
    }

    /// <summary>Сервер назвал версии; релиз новее работающего клиента — обновление предлагается.</summary>
    public void RequestUpdate(int latestVersion, int minimumVersion, string baseUrl)
    {
        int current = ClientProtocolVersion.ClientVersion;
        int target = Math.Max(latestVersion, minimumVersion);
        if (target <= current)
        {
            return;
        }

        if (_store == null)
        {
            // Сборка вне раскладки установки обновляется только вручную.
            if (minimumVersion > current)
            {
                ShowManual(target);
            }

            return;
        }

        bool mandatory = minimumVersion > current;
        if (_targetVersion == target)
        {
            if (_state is State.Downloading or State.Applying)
            {
                MakeMandatory(mandatory);
                return;
            }

            if (_state == State.Ready)
            {
                // Минимум догнал скачанный релиз: обновляться немедленно.
                if (mandatory)
                {
                    RestartNow();
                }

                return;
            }
        }
        else
        {
            // Другой релиз: прошлая закачка не нужна, её уберёт Sweep следующего запуска.
            _run?.Cancel();
        }

        _targetVersion = target;
        _minimumVersion = minimumVersion;
        _mandatory = mandatory;
        _baseUrl = baseUrl;
        _manifest = null;
        _state = State.Idle;
        _reporter.Reset();
        if (_mandatory)
        {
            Show(ClientUpdateText.Mandatory(_localization, target), -1f, string.Empty, s_noActions);
            StartDownload();
        }
        else
        {
            // Обновление ждёт кнопки игрока в меню.
            _presenter.Hide();
            NotifyChanged();
        }
    }

    public void Open()
    {
        switch (_state)
        {
            case State.Ready:
                ShowReadyPrompt();
                return;
            case State.Idle:
            case State.Failed:
                if (!_mandatory && _store != null && _targetVersion > 0)
                {
                    _reporter.Reset();
                    StartDownload();
                }

                break;
        }
    }

    public void Cancel()
    {
        if (_mandatory || _state != State.Downloading)
        {
            return;
        }

        _run?.Cancel();
        _state = State.Idle;
        _reporter.Report(_targetVersion, ClientUpdatePhase.Idle, 0, ClientUpdateFailure.None);
        _presenter.Hide();
        NotifyChanged();
    }

    private void StartDownload()
    {
        CancellationTokenSource run = new();
        _run?.Cancel();
        _run?.Dispose();
        _run = run;
        try
        {
            _operations.Run(RunOperation, async supervisorToken =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(supervisorToken, run.Token);
                await RunAsync(_targetVersion, linked.Token);
            });
        }
        catch (ObjectDisposedException)
        {
            // Приложение закрывается: обновление начнёт следующий запуск.
            run.Dispose();
        }
    }

    private async UniTask BootAsync(CancellationToken cancellationToken)
    {
        ReleaseStore store = _store!;
        UpdateState? state = await UniTask.RunOnThreadPool(() => store.LoadState(), cancellationToken: cancellationToken);
        _unconfirmed = state is { Unconfirmed: > 0 } && state.Unconfirmed == _version;
        if (_unconfirmed)
        {
            _operations.Run(ConfirmOperation, ConfirmLaterAsync);
            return;
        }

        await UniTask.RunOnThreadPool(() => store.Sweep(_version), cancellationToken: cancellationToken);
    }

    private async UniTask ConfirmLaterAsync(CancellationToken cancellationToken)
    {
        await UniTask.Delay(s_confirmDelay, cancellationToken: cancellationToken);
        await ConfirmAsync(cancellationToken);
    }

    // Версия работает тридцать секунд без сбоя — прежняя больше не нужна.
    private async UniTask ConfirmAsync(CancellationToken cancellationToken)
    {
        if (!_unconfirmed)
        {
            return;
        }

        // Скачанный, но не включённый релиз не трогаем: к нему вернутся по кнопке игрока.
        int keep = _state == State.Ready ? _targetVersion : 0;
        int version = _version;
        bool confirmed = await UniTask.RunOnThreadPool(
            () => Confirm(_store!, version, keep),
            cancellationToken: cancellationToken);
        _unconfirmed = !confirmed;
    }

    private static bool Confirm(ReleaseStore store, int version, int keepVersion)
    {
        UpdateState? state = store.LoadState();
        if (state is null || state.Unconfirmed != version)
        {
            return false;
        }

        store.Confirm(version, keepVersion);
        return true;
    }

    private async UniTask RunAsync(int target, CancellationToken cancellationToken)
    {
        ReleaseStore store = _store!;
        try
        {
            if (ReleaseBlocklist.Contains(store.BlocklistPath, target))
            {
                throw new ReleaseUpdateException(
                    ClientUpdateFailure.ApplyFailed,
                    $"Релиз {target} возвращён после сбоев на старте и не ставится сам.");
            }

            if (!store.IsWritable())
            {
                throw new ReleaseUpdateException(
                    ClientUpdateFailure.NotWritable,
                    $"Каталог версий не доступен для записи: {store.VersionsDirectory}");
            }

            if (_unconfirmed)
            {
                await ConfirmAsync(cancellationToken);
            }

            _state = State.Downloading;
            _speed.Reset();
            _reporter.Report(target, ClientUpdatePhase.Downloading, 0, ClientUpdateFailure.None);
            NotifyChanged();
            Show(ClientUpdateText.Checking(_localization), 0f, string.Empty, CancelActions());

            await UniTask.RunOnThreadPool(() => store.Sweep(_version), cancellationToken: cancellationToken);
            await UniTask.RunOnThreadPool(() => store.DeleteOtherDownloading(target), cancellationToken: cancellationToken);

            ClientReleaseManifest manifest = await _fetcher!.FetchManifestAsync(_baseUrl, target, cancellationToken);
            List<ClientReleaseFile> files = await UniTask.RunOnThreadPool(() => store.Plan(manifest), cancellationToken: cancellationToken);
            long pending = await UniTask.RunOnThreadPool(() => store.PendingBytes(target, files), cancellationToken: cancellationToken);
            long free = store.FreeBytes();
            if (free >= 0 && free < pending + FreeSpaceMarginBytes)
            {
                throw new ReleaseUpdateException(
                    ClientUpdateFailure.NotWritable,
                    $"Мало места: нужно {pending} байт, свободно {free}.");
            }

            await DownloadAsync(target, files, cancellationToken);
            _manifest = manifest;
            if (_mandatory)
            {
                await ApplyAndExitAsync();
                return;
            }

            _state = State.Ready;
            _reporter.Report(target, ClientUpdatePhase.Ready, 100, ClientUpdateFailure.None);
            NotifyChanged();
            ShowReadyPrompt();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Отмена, другой релиз или выход.
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Debug.LogWarning($"[ClientUpdate] Релиз {target} не установлен: {exception}");
            Fail(exception);
        }
    }

    // Прогресс читается тиками по живым байтам закачки: шкала идёт и внутри
    // большого файла, скорость — скользящая по тем же точкам.
    private async UniTask DownloadAsync(int target, List<ClientReleaseFile> files, CancellationToken cancellationToken)
    {
        using var ticker = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Tick(target, ticker.Token).Forget();
        try
        {
            await _fetcher!.DownloadAsync(_baseUrl, target, files, cancellationToken);
        }
        finally
        {
            ticker.Cancel();
        }
    }

    private async UniTaskVoid Tick(int target, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                // Тик, успевший сработать после отмены, не должен вернуть закрытое окно.
                if (!cancellationToken.IsCancellationRequested)
                {
                    ReportDownload(target);
                }

                await UniTask.Delay(ProgressTickMilliseconds, cancellationToken: cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Закачка кончилась или отменена.
        }
    }

    private async UniTask ApplyAndExitAsync()
    {
        int target = _targetVersion;
        _state = State.Applying;
        _reporter.Report(target, ClientUpdatePhase.Applying, 0, ClientUpdateFailure.None);
        NotifyChanged();
        Show(ClientUpdateText.Installing(_localization), 1f, string.Empty, s_noActions);

        // Начатое переключение не прерывается: указатель либо не тронут, либо переведён целиком.
        bool switched = await UniTask.RunOnThreadPool(() => Switch(target), cancellationToken: CancellationToken.None);
        if (!switched)
        {
            throw new ReleaseUpdateException(
                ClientUpdateFailure.ApplyFailed,
                $"Не удалось поставить релиз {target} на место и переключить установку.");
        }

        Show(ClientUpdateText.Restarting(_localization), 1f, string.Empty, s_noActions);
        RestartThroughLauncher(target);
        UpdateProcess.Quit();
    }

    // Версия встаёт на место сверкой с манифестом и одним переименованием; установка переключается записью «current».
    private bool Switch(int target)
    {
        try
        {
            _store!.Finalize(target, _manifest!);
            _store.SwitchTo(target, _version);
            return true;
        }
        catch (Exception exception) when (exception is ReleaseApplyException or IOException or UnauthorizedAccessException)
        {
            Debug.LogWarning($"[ClientUpdate] Релиз {target} не переключён: {exception}");
            return false;
        }
    }

    // Новую версию после выхода этого процесса откроет лаунчер; нет лаунчера — открывается её исполняемый файл напрямую.
    private void RestartThroughLauncher(int target)
    {
        ReleaseStore store = _store!;
        IReadOnlyList<string> arguments = LauncherStart.GameArguments();
        if (LauncherStart.TryStart(store.LauncherPath, System.Diagnostics.Process.GetCurrentProcess().Id, arguments)
            || LauncherStart.TryStartExecutable(store.GameExecutable(target), arguments))
        {
            return;
        }

        Debug.LogWarning($"[ClientUpdate] Лаунчер не запустился: откройте {store.GameExecutable(target)} вручную.");
    }

    private void ShowManual(int target) =>
        _presenter.Show(
            ClientUpdateText.Manual(_localization, target),
            -1f,
            string.Empty,
            new[] { new ClientUpdateAction(ClientUpdateText.Exit(_localization), Application.Quit) },
            fullscreen: true);

    private void ShowReadyPrompt() =>
        _presenter.Show(
            ClientUpdateText.Ready(_localization, _targetVersion),
            -1f,
            string.Empty,
            new[]
            {
                new ClientUpdateAction(ClientUpdateText.RestartNow(_localization), RestartNow),
                new ClientUpdateAction(ClientUpdateText.Later(_localization), _presenter.Hide),
            },
            fullscreen: false);

    private ClientUpdateAction[] CancelActions() =>
        new[] { new ClientUpdateAction(ClientUpdateText.Cancel(_localization), Cancel) };

    private void RestartNow() => _operations.Run(RunOperation, _ => ApplyAndExitAsync());

    // Фон становится обязательным, пока релиз качается: экран закрывается, по готовности клиент перезапустится.
    private void MakeMandatory(bool mandatory)
    {
        if (mandatory && !_mandatory)
        {
            _mandatory = true;
            Show(ClientUpdateText.Mandatory(_localization, _targetVersion), -1f, string.Empty, s_noActions);
        }
    }

    private void Fail(Exception exception)
    {
        ClientUpdateFailure failure = Classify(exception);
        _state = State.Failed;
        _reporter.Report(_targetVersion, ClientUpdatePhase.Failed, 0, failure);
        NotifyChanged();
        Show(
            ClientUpdateText.Failed(_localization, _targetVersion, failure),
            -1f,
            string.Empty,
            _mandatory
                ? new[]
                {
                    new ClientUpdateAction(ClientUpdateText.Retry(_localization), Retry),
                    new ClientUpdateAction(ClientUpdateText.Exit(_localization), Application.Quit),
                }
                : new[]
                {
                    new ClientUpdateAction(ClientUpdateText.Retry(_localization), Retry),
                    new ClientUpdateAction(ClientUpdateText.Close(_localization), _presenter.Hide),
                });
    }

    private void Retry()
    {
        ReleaseBlocklist.Remove(_store!.BlocklistPath, _targetVersion);
        if (_mandatory)
        {
            RequestUpdate(_targetVersion, _minimumVersion, _baseUrl);
        }
        else
        {
            Open();
        }
    }

    private static ClientUpdateFailure Classify(Exception exception) => exception switch
    {
        ReleaseUpdateException update => update.Failure,
        ReleaseDownloadException => ClientUpdateFailure.ManifestUnavailable,
        IOException or UnauthorizedAccessException => ClientUpdateFailure.NotWritable,
        _ => ClientUpdateFailure.ApplyFailed,
    };

    private void Show(string message, float progress, string detail, IReadOnlyList<ClientUpdateAction> actions) =>
        _presenter.Show(message, progress, detail, actions, _mandatory);

    private void NotifyChanged() => Changed?.Invoke();

    private void ReportDownload(int target)
    {
        if (_state != State.Downloading)
        {
            return;
        }

        ReleaseFetcher fetcher = _fetcher!;
        long total = fetcher.TotalBytes;
        long done = Math.Min(fetcher.ReceivedBytes, total);
        int percent = total > 0 ? (int)(done * 100 / total) : 0;
        _speed.Sample(done, TransferSpeed.NowSeconds);
        _reporter.Report(target, ClientUpdatePhase.Downloading, percent, ClientUpdateFailure.None);

        if (_mandatory)
        {
            Show(ClientUpdateText.Downloading(_localization, percent), percent / 100f, string.Empty, s_noActions);
            return;
        }

        Show(
            ClientUpdateText.DownloadingVersion(_localization, target),
            percent / 100f,
            ClientUpdateText.Transfer(_localization, done, total, _speed.BytesPerSecond),
            CancelActions());
    }

    private void OnQuitting()
    {
        try
        {
            if (_unconfirmed && _store is { } store)
            {
                // Обычный выход: лаунчер не посчитает этот запуск сбоем.
                UpdateState? state = store.LoadState();
                if (state is { Running: true })
                {
                    state.Running = false;
                    store.SaveState(state);
                }
            }

            // Скачанный релиз, который игрок не перезапустил: установка переключится сейчас,
            // новую версию откроет лаунчер при следующем запуске.
            if (_state == State.Ready && !Switch(_targetVersion))
            {
                Debug.LogWarning("[ClientUpdate] Релиз останется скачанным до следующего запуска.");
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }
}
