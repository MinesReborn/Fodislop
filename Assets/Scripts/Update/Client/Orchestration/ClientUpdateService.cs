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
// хеши файлов, затем заменяет файлы игры — не сам (они открыты, пока он
// работает), а помощником после выхода.
//
// Клиент ниже минимума обновляется обязательно: экран заблокирован, по готовности
// клиент перезапускается. Клиент между минимумом и актуальной версией скачивает
// релиз в фоне и предлагает перезапуск; без ответа релиз ставится при выходе.
public sealed class ClientUpdateService : IStartable, IDisposable
{
    private const string BootOperation = "client_update_boot";
    private const string RunOperation = "client_update";
    private const string ConfirmOperation = "client_update_confirm";
    private const long FreeSpaceMarginBytes = 64L * 1024 * 1024;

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

    private ReleaseInstaller? _installer;
    private ReleaseFetcher? _fetcher;
    private CancellationTokenSource? _run;
    private State _state;
    private int _targetVersion;
    private int _minimumVersion;
    private bool _mandatory;
    private string _baseUrl = string.Empty;
    private List<ReleaseStep>? _steps;

    // Журнал применённого релиза этой версии: резерв живёт, пока версия не доказала, что запускается.
    private ReleaseJournal? _unconfirmed;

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

    public void Start()
    {
        Application.quitting += OnQuitting;
        if (ClientReleasePlatformId.Current.Length == 0)
        {
            return;
        }

        _installer = new ReleaseInstaller(UpdatePaths.GameDirectory, UpdatePaths.DataDirectoryName);
        _fetcher = new ReleaseFetcher(_downloader, _installer);
        _operations.Run(BootOperation, BootAsync);
    }

    public void Dispose()
    {
        Application.quitting -= OnQuitting;
        _run?.Cancel();
    }

    /// <summary>Сервер назвал версии; релиз новее работающего клиента — обновление начинается.</summary>
    public void RequestUpdate(int latestVersion, int minimumVersion, string baseUrl)
    {
        ReleaseInstaller? installer = _installer;
        int current = ClientProtocolVersion.ClientVersion;
        int target = Math.Max(latestVersion, minimumVersion);
        if (installer == null || target <= current)
        {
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

        _targetVersion = target;
        _minimumVersion = minimumVersion;
        _mandatory = mandatory;
        _baseUrl = baseUrl;
        _steps = null;
        _state = State.Idle;
        _reporter.Reset();
        if (_mandatory)
        {
            Show(ClientUpdateText.Mandatory(_localization, target));
        }

        CancellationTokenSource run = new();
        _run?.Cancel();
        _run?.Dispose();
        _run = run;
        try
        {
            _operations.Run(RunOperation, async supervisorToken =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(supervisorToken, run.Token);
                await RunAsync(target, linked.Token);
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
        ReleaseInstaller installer = _installer!;
        ReleaseJournal? journal = await UniTask.RunOnThreadPool(() => installer.LoadJournal(), cancellationToken: cancellationToken);
        switch (journal?.Phase)
        {
            case ReleaseJournal.ApplyingPhase:
            case ReleaseJournal.RollingBackPhase:
                // Ранний разбор до журнала не дошёл. Он завершается перезапуском процесса.
                await UniTask.RunOnThreadPool(() => UpdateBoot.Run(installer), cancellationToken: cancellationToken);
                return;
            case ReleaseJournal.AppliedPhase when journal!.Version == ClientProtocolVersion.ClientVersion:
                _unconfirmed = journal;
                _operations.Run(ConfirmOperation, ConfirmLaterAsync);
                return;
            case ReleaseJournal.AppliedPhase:
                await UniTask.RunOnThreadPool(() => installer.Confirm(journal!), cancellationToken: cancellationToken);
                return;
        }

        await UniTask.RunOnThreadPool(() => installer.Sweep(ClientProtocolVersion.ClientVersion), cancellationToken: cancellationToken);
    }

    private async UniTask ConfirmLaterAsync(CancellationToken cancellationToken)
    {
        await UniTask.Delay(s_confirmDelay, cancellationToken: cancellationToken);
        await ConfirmAsync(cancellationToken);
    }

    // Версия работает тридцать секунд без сбоя — резервы прежней больше не нужны.
    private async UniTask ConfirmAsync(CancellationToken cancellationToken)
    {
        if (_unconfirmed is not { } journal)
        {
            return;
        }

        ReleaseInstaller installer = _installer!;
        if (await UniTask.RunOnThreadPool(() => installer.Confirm(journal), cancellationToken: cancellationToken))
        {
            _unconfirmed = null;
        }
    }

    private async UniTask RunAsync(int target, CancellationToken cancellationToken)
    {
        ReleaseInstaller installer = _installer!;
        try
        {
            if (ReleaseBlocklist.Contains(installer.BlocklistPath, target))
            {
                throw new ReleaseUpdateException(
                    ClientUpdateFailure.ApplyFailed,
                    $"Релиз {target} возвращён после сбоев на старте и не ставится сам.");
            }

            if (!installer.IsWritable())
            {
                throw new ReleaseUpdateException(
                    ClientUpdateFailure.NotWritable,
                    $"Папка игры не доступна для записи: {installer.GameDirectory}");
            }

            if (_unconfirmed != null)
            {
                await ConfirmAsync(cancellationToken);
            }

            if (_mandatory)
            {
                Show(ClientUpdateText.Checking(_localization));
            }

            await UniTask.RunOnThreadPool(() => installer.Sweep(ClientProtocolVersion.ClientVersion), cancellationToken: cancellationToken);
            await UniTask.RunOnThreadPool(() => installer.DeleteOtherStaging(target), cancellationToken: cancellationToken);

            _state = State.Downloading;
            _reporter.Report(target, ClientUpdatePhase.Downloading, 0, ClientUpdateFailure.None);
            ClientReleaseManifest manifest = await _fetcher!.FetchManifestAsync(_baseUrl, target, cancellationToken);
            List<ReleaseStep> steps = await UniTask.RunOnThreadPool(() => installer.Plan(manifest), cancellationToken: cancellationToken);
            long pending = await UniTask.RunOnThreadPool(() => installer.PendingBytes(target, steps), cancellationToken: cancellationToken);
            long free = installer.FreeBytes();
            if (free >= 0 && free < pending + FreeSpaceMarginBytes)
            {
                throw new ReleaseUpdateException(
                    ClientUpdateFailure.NotWritable,
                    $"Мало места: нужно {pending} байт, свободно {free}.");
            }

            await _fetcher.DownloadAsync(_baseUrl, target, steps, percent => ReportDownload(target, percent), cancellationToken);
            _steps = steps;
            if (_mandatory)
            {
                await ApplyAndExitAsync();
                return;
            }

            _state = State.Ready;
            _reporter.Report(target, ClientUpdatePhase.Ready, 100, ClientUpdateFailure.None);
            ShowReadyPrompt();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Другой релиз или выход.
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Debug.LogWarning($"[ClientUpdate] Релиз {target} не установлен: {exception}");
            Fail(exception);
        }
    }

    private async UniTask ApplyAndExitAsync()
    {
        ReleaseInstaller installer = _installer!;
        int target = _targetVersion;
        _state = State.Applying;
        _reporter.Report(target, ClientUpdatePhase.Applying, 0, ClientUpdateFailure.None);
        Show(ClientUpdateText.Installing(_localization));
        bool started = await UniTask.RunOnThreadPool(() => Install(relaunch: true));
        if (!started)
        {
            // Файлы не тронуты: клиент продолжает работу.
            throw new ReleaseUpdateException(
                ClientUpdateFailure.RelaunchFailed,
                $"Помощник обновления не запустился: {installer.RootDirectory}");
        }

        Show(ClientUpdateText.Restarting(_localization));
        UpdateProcess.Quit();
    }

    // Журнал пишется до запуска помощника: по нему тот и раскладывает файлы после выхода.
    private bool Install(bool relaunch)
    {
        ReleaseInstaller installer = _installer!;
        ReleaseJournal journal = installer.Begin(_targetVersion, _steps!);
        List<ReleaseMove> moves = installer.PendingApplyMoves(journal, verifyInstalled: false, out bool broken);
        if (broken || !UpdateLaunch.TryStartHelper(installer, moves, relaunch))
        {
            ReleaseJournalStore.Delete(installer.JournalPath);
            return false;
        }

        return true;
    }

    private void ShowReadyPrompt()
    {
        int target = _targetVersion;
        _presenter.ShowActions(
            ClientUpdateText.Ready(_localization, target),
            new[]
            {
                new ClientUpdateAction(ClientUpdateText.RestartNow(_localization), RestartNow),
                new ClientUpdateAction(ClientUpdateText.Later(_localization), _presenter.Hide),
            },
            blocking: false);
    }

    private void RestartNow() => _operations.Run(RunOperation, _ => ApplyAndExitAsync());

    // Фон становится обязательным, пока релиз качается: экран блокируется, по готовности клиент перезапустится.
    private void MakeMandatory(bool mandatory)
    {
        if (mandatory && !_mandatory)
        {
            _mandatory = true;
            Show(ClientUpdateText.Mandatory(_localization, _targetVersion));
        }
    }

    private void Fail(Exception exception)
    {
        ClientUpdateFailure failure = Classify(exception);
        _state = State.Failed;
        _reporter.Report(_targetVersion, ClientUpdatePhase.Failed, 0, failure);
        if (!_mandatory)
        {
            // Фоновое обновление не мешает игре: сбой виден серверу и в журнале.
            _presenter.Hide();
            return;
        }

        _presenter.ShowActions(
            ClientUpdateText.Failed(_localization, _targetVersion, failure),
            new[]
            {
                new ClientUpdateAction(ClientUpdateText.Retry(_localization), Retry),
                new ClientUpdateAction(ClientUpdateText.Exit(_localization), Application.Quit),
            },
            blocking: true);
    }

    private void Retry()
    {
        ReleaseBlocklist.Remove(_installer!.BlocklistPath, _targetVersion);
        RequestUpdate(_targetVersion, _minimumVersion, _baseUrl);
    }

    private static ClientUpdateFailure Classify(Exception exception) => exception switch
    {
        ReleaseUpdateException update => update.Failure,
        ReleaseDownloadException => ClientUpdateFailure.ManifestUnavailable,
        IOException or UnauthorizedAccessException => ClientUpdateFailure.NotWritable,
        _ => ClientUpdateFailure.ApplyFailed,
    };

    private void Show(string message) => _presenter.ShowProgress(message, -1f);

    private void ReportDownload(int target, int percent)
    {
        _reporter.Report(target, ClientUpdatePhase.Downloading, percent, ClientUpdateFailure.None);
        if (_mandatory)
        {
            _presenter.ShowProgress(ClientUpdateText.Downloading(_localization, percent), percent / 100f);
        }
    }

    private void OnQuitting()
    {
        try
        {
            if (_unconfirmed is { } journal)
            {
                journal.Running = false;
                _installer!.SaveJournal(journal);
            }

            // Фоновый релиз, который игрок не перезапустил, ставится сейчас: помощник разложит файлы после выхода.
            if (_state == State.Ready && !Install(relaunch: false))
            {
                Debug.LogWarning("[ClientUpdate] Помощник обновления не запустился: релиз останется в staging до следующего запуска.");
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }
}
