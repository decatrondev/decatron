using System.Text.RegularExpressions;
using Decatron.Discord.Models;

namespace Decatron.Discord;

/// <summary>El mensaje del canal de registro: uno por acción, con las personas en las que cambió algo.</summary>
public static class DiscordMemberLogText
{
    /// <summary>null si no hay nada que contar: a nadie le cambió nada, o es un rol o apodo y no se pidieron.</summary>
    public static string? Of(DiscordMemberAction job, MemberActionParams p, List<MemberActionTarget> targets, DiscordMemberLog log)
    {
        var done = targets.Where(t => t.Status == "ok").ToList();
        if (done.Count == 0 || (!log.Everything && job.Action is ("role_add" or "role_remove" or "nick"))) return null;
        var en = log.Lang == "en";
        string Person(MemberActionTarget t) => $"**{Plain(t.Name)}** (<@{t.Id}>)";
        var who = done.Count == 1 ? Person(done[0]) : en ? $"{done.Count} people" : $"{done.Count} personas";
        var role = $"**{Plain(p.RoleName ?? "")}**";
        var deleted = p.DeleteDays switch { 0 => "", 1 => en ? " and deleted their messages from the last day" : " y borró sus mensajes del último día", _ => en ? $" and deleted their messages from the last {p.DeleteDays} days" : $" y borró sus mensajes de los últimos {p.DeleteDays} días" };
        var what = job.Action switch
        {
            "timeout" => en ? $"timed out {who} for {Time(p.Minutes, true)}" : $"aisló a {who} durante {Time(p.Minutes, false)}",
            "untimeout" => en ? $"removed the timeout of {who}" : $"quitó el aislamiento a {who}",
            "kick" => en ? $"kicked {who}" : $"expulsó a {who}",
            "ban" => (en ? $"banned {who}" : $"vetó a {who}") + deleted,
            "unban" => en ? $"removed the ban of {who}" : $"quitó el veto a {who}",
            "role_add" => en ? $"gave the role {role} to {who}" : $"dio el rol {role} a {who}",
            "role_remove" => en ? $"removed the role {role} from {who}" : $"quitó el rol {role} a {who}",
            _ => p.Nick == null ? (en ? $"removed the nickname of {who}" : $"quitó el apodo a {who}") : en ? $"changed the nickname of {who} to **{Plain(p.Nick)}**" : $"cambió el apodo de {who} a **{Plain(p.Nick)}**"
        };
        var text = $"**{Plain(job.UserName)}** {what}.";
        if (job.Reason != null) text += $"\n{(en ? "Reason" : "Motivo")}: {Plain(job.Reason)}";
        if (done.Count > 1) text += "\n\n" + string.Join("\n", done.Select(Person));
        return text.Length > 4096 ? text[..4095] + "…" : text;
    }

    public static string Welcome(string name, bool en) => en ? $"**{Plain(name)}** chose this channel to show the member actions done from Decatron."
        : $"**{Plain(name)}** eligió este canal para mostrar las acciones sobre miembros que se hagan desde Decatron.";

    // Un nombre o un motivo no pueden dar formato ni crear enlaces en el mensaje.
    private static string Plain(string s) => Regex.Replace(s, @"[\\*_~`|>\[\]()#<@:]", @"\$0");

    private static string Time(int minutes, bool en)
    {
        var (n, one, many) = minutes % 1440 == 0 ? (minutes / 1440, en ? "day" : "día", en ? "days" : "días") : minutes % 60 == 0 ? (minutes / 60, en ? "hour" : "hora", en ? "hours" : "horas") : (minutes, en ? "minute" : "minuto", en ? "minutes" : "minutos");
        return $"{n} {(n == 1 ? one : many)}";
    }
}
