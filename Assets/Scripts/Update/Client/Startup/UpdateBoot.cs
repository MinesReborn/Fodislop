#nullable enable

using System;
using System.Collections.Generic;
using Kern.Core;
using UnityEngine;

namespace Kern.Update;

// Самый ранний разбор обновления — до загрузки первой сцены. Если прошлый
// запуск оборвался на применении, файлы игры разложены наполовину: продолжить
// может только помощник после выхода, поэтому клиент отдаёт ему остаток и
// закрывается. Здесь же новая версия доказывает, что запускается: три сбоя
// подряд — и резерв возвращается на место.
internal static class UpdateBoot
{
    public const int MaxHelperRuns = 3;

    public const int MaxFailedAttempts = 3;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResumePendingUpdate()
    {
        if (ClientReleasePlatformId.Current.Length == 0)
        {
            return;
        }

        try
        {
            Run(new ReleaseInstaller(UpdatePaths.GameDirectory, UpdatePaths.DataDirectoryName));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    // internal: вызывается и службой, если ранний разбор не дошёл до журнала.
    internal static void Run(ReleaseInstaller installer)
    {
        ReleaseJournal? journal = installer.LoadJournal();
        switch (journal?.Phase)
        {
            case ReleaseJournal.ApplyingPhase:
                ContinueApply(installer, journal!);
                break;
            case ReleaseJournal.AppliedPhase:
                TrackApplied(installer, journal!);
                break;
            case ReleaseJournal.RollingBackPhase:
                ContinueRollback(installer, journal!);
                break;
            case null:
                break;
            default:
                ReleaseJournalStore.Delete(installer.JournalPath);
                break;
        }
    }

    private static void ContinueApply(ReleaseInstaller installer, ReleaseJournal journal)
    {
        List<ReleaseMove> moves = installer.PendingApplyMoves(journal, verifyInstalled: true, out bool broken);
        if (moves.Count == 0 && !broken)
        {
            installer.MarkApplied(journal);
            return;
        }

        // Шаг невыполним (скачанный файл потерян) или помощник не справился — назад.
        if (broken || !HandOver(installer, journal, moves))
        {
            installer.MarkRollingBack(journal);
            ContinueRollback(installer, journal);
        }
    }

    private static void ContinueRollback(ReleaseInstaller installer, ReleaseJournal journal)
    {
        List<ReleaseMove> moves = installer.PendingRollbackMoves(journal);
        if (moves.Count == 0 || !HandOver(installer, journal, moves))
        {
            // Откатывать больше нечего — или помощник исчерпал попытки: сколько смогли.
            installer.FinishRollback(journal);
        }
    }

    // Отдаёт перемещения помощнику и закрывает клиент. false — помощник не
    // запустился или исчерпал попытки.
    private static bool HandOver(ReleaseInstaller installer, ReleaseJournal journal, List<ReleaseMove> moves)
    {
        if (journal.HelperRuns >= MaxHelperRuns || !UpdateLaunch.TryStartHelper(installer, moves, relaunch: true))
        {
            return false;
        }

        journal.HelperRuns++;
        installer.SaveJournal(journal);
        UpdateProcess.Kill();
        return true;
    }

    private static void TrackApplied(ReleaseInstaller installer, ReleaseJournal journal)
    {
        // Работает не та версия, что применена: такой журнал не подтвердить и не откатить — только убрать.
        if (journal.Version != ClientProtocolVersion.ClientVersion)
        {
            installer.Confirm(journal);
            return;
        }

        journal.Attempts = journal.Running ? journal.Attempts + 1 : 0;
        journal.Running = true;
        installer.SaveJournal(journal);
        if (journal.Attempts >= MaxFailedAttempts)
        {
            installer.MarkRollingBack(journal);
            ContinueRollback(installer, journal);
        }
    }
}
