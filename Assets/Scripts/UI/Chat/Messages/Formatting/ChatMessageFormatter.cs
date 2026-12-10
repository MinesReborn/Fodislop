#nullable enable

using System;
using System.Text;
using System.Text.RegularExpressions;
using MinesServer.Networking.Server.Packets.Chat;
using UnityEngine;

namespace Kern.UI.Chat;

internal static class ChatMessageFormatter
{
    private static readonly Regex s_noparseClose = new("</noparse", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool s_invalidMuteExpiryLogged;
    private static readonly TimeSpan s_unreadableTimeReportInterval = TimeSpan.FromSeconds(10);
    private static DateTimeOffset s_lastUnreadableTimeReport = DateTimeOffset.MinValue;

    // Ник и текст пишет другой игрок, а строка уходит в метку с разметкой:
    // без экранирования <size>, <color>, <sprite> и подделка системного
    // сообщения доступны любому. Текст оборачивается в noparse, а закрывающий
    // тег внутри разрывается невидимым пробелом, чтобы из обёртки не выйти.
    public static string PlainText(string? text)
    {
        var sb = new StringBuilder();
        AppendPlainText(sb, text);
        return sb.ToString();
    }

    private static void AppendPlainText(StringBuilder sb, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        sb.Append("<noparse>");
        sb.Append(s_noparseClose.Replace(text, "<\u200B/noparse"));
        sb.Append("</noparse>");
    }

    // Строка ленты (макет visual/kern-ui .chat-log li): ник жирно цветом сервера, текст цветом сервера.
    // Время — отдельной моно-подписью (FormatTime): в rich text панели нет тега шрифта
    public static string FormatGlobal(ChatMessagePacket msg)
    {
        var sb = new StringBuilder(160);
        AppendBody(sb, msg);
        return sb.ToString();
    }

    // Время сообщения — из пакета, в местном часовом поясе: «18:42» (как метка
    // читается — ChatTimestamp). Нулевая, битая или нечитаемая метка — время не
    // показывается, строка остаётся
    public static string FormatTime(ChatMessagePacket msg)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (ChatTimestamp.TryToLocal(msg.Timestamp, now, out DateTimeOffset local))
        {
            return local.Hour.ToString("D2") + ":" + local.Minute.ToString("D2");
        }

        if (msg.Timestamp > 0)
        {
            ReportUnreadableTime(msg.Timestamp, now);
        }

        return string.Empty;
    }

    // Значение пришло, но временем не читается: в лог уходят само значение и
    // часы клиента — по ним видно, что именно ставит сервер. Не чаще раза
    // в интервал: история приходит страницей целиком, и повторный запрос снова
    // прогоняет каждую строку через FormatTime
    private static void ReportUnreadableTime(long timestamp, DateTimeOffset now)
    {
        if (now - s_lastUnreadableTimeReport < s_unreadableTimeReportInterval)
        {
            return;
        }

        s_lastUnreadableTimeReport = now;
        Debug.LogWarning(
            $"[GlobalChat] Отметка времени чата не читается как время: сервер прислал {timestamp}, " +
            $"на клиенте {now.ToLocalTime():yyyy-MM-dd HH:mm:ss}. Время строки не показывается.");
    }

    // Строка свёрнутого чата (макет .chat-peek li): «ник: текст» без времени
    public static string FormatPeek(ChatMessagePacket msg)
    {
        var sb = new StringBuilder(128);
        AppendBody(sb, msg);
        return sb.ToString();
    }

    // Строка-превью пикера цвета: «Ник: текст» тем цветом, каким строка ляжет
    // в ленту (ник жирным и текст — одним выбранного цветом, как на проводе)
    public static string FormatColorPreview(System.Drawing.Color color, string nick, string text)
    {
        var sb = new StringBuilder(128);
        sb.Append("<b><color=#");
        AppendHex(sb, color);
        sb.Append('>');
        AppendPlainText(sb, nick);
        sb.Append("</color></b>: <color=#");
        AppendHex(sb, color);
        sb.Append('>');
        AppendPlainText(sb, text);
        sb.Append("</color>");
        return sb.ToString();
    }

    private static void AppendBody(StringBuilder sb, ChatMessagePacket msg)
    {
        sb.Append("<b><color=#");
        AppendHex(sb, msg.NicknameColor);
        sb.Append('>');
        AppendPlainText(sb, msg.PlayerName);
        sb.Append("</color></b>: <color=#");
        AppendHex(sb, msg.MessageColor);
        sb.Append('>');
        AppendPlainText(sb, msg.Message);
        sb.Append("</color>");
    }

    private static void AppendHex(StringBuilder sb, System.Drawing.Color color)
    {
        sb.Append(color.R.ToString("X2"));
        sb.Append(color.G.ToString("X2"));
        sb.Append(color.B.ToString("X2"));
    }

    public static string FormatMuteEnd(long unixTimestamp)
    {
        if (ChatTimestamp.TryToLocal(unixTimestamp, DateTimeOffset.UtcNow, out DateTimeOffset local))
        {
            return local.ToString("g");
        }

        // Серверный ввод не должен ронять клиент: битая или нечитаемая метка
        // в пакете мута — это данные, а не контрактная ошибка. Отображаем как есть.
        if (s_invalidMuteExpiryLogged)
        {
            return unixTimestamp.ToString();
        }

        s_invalidMuteExpiryLogged = true;
        Debug.LogWarning(
            $"[GlobalChat] Mute packet contains unreadable expiry timestamp: {unixTimestamp}");
        return unixTimestamp.ToString();
    }
}
