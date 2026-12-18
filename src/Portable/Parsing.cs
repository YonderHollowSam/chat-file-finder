// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Watch;

public static class Parsing
{
    private static readonly Regex Span = new(
        @"\G(?:session_loop|submission_dispatch|codex\.turn_input|turn|session_task\.run|run_turn|run_sampling_request|try_run_sampling_request|receiving_stream|handle_responses)(?:\{[^{}\r\n]*\})?:[ ]*", RegexOptions.CultureInvariant);
    private static readonly Regex Field = new(
        """(?:^|[\s{])(?<key>thread[._]id|conversation[._]id|turn[._]id|response[._]id)="?(?<value>[\w.-]+)"?(?=[\s}]|$)""");
    private static readonly Regex ModelReport = new(
        @"\Aserver reported model (?<s>\S+) (?:\(matches requested model\)|while requested model was (?<q>\S+))\z");
    private static readonly Regex TuiPrefix = new(
        @"\A(?<time>\d{4}-\d\d-\d\dT\S+)\s+(?<level>INFO|WARN)\s+(?<context>.*?)codex_core::session: (?<msg>server reported model [^\r\n]+)\z");
    private static readonly Regex Ansi = new(@"\x1b\[[0-9;]*m");
    private static readonly Regex CliMessage = new(
        @"\Amodel rerouted: (?<from>\S+) -> (?<to>\S+) \((?<why>[a-zA-Z0-9_.:-]{1,100})\)\z");

    public static bool Object(JsonElement element) => element.ValueKind == JsonValueKind.Object &&
        element.EnumerateObject().Select(x=>x.Name).Distinct().Count() == element.EnumerateObject().Count();

    public static Identity? Header(JsonElement element,string instance,bool posix=false)
    {
        if (!Object(element) || element.Str("type") != "session_meta" ||
            !element.TryGetProperty("payload",out var p) || !Object(p)) return null;
        var thread = Safe.Id(p.Str("id"));
        var client = p.Str("originator") == "Codex Desktop" ? "桌面" :
            p.Str("source") is "cli" or "exec" || p.Str("originator").Contains("cli",StringComparison.OrdinalIgnoreCase)
            ? "CLI" : "本地";
        bool child = p.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.Object &&
                     src.TryGetProperty("subagent",out _);
        string role = p.Str("thread_source") switch {
            "guardian_review" => "自动审查", "subagent" => "子任务", "agent_created_thread" => "关联任务",
            _ when child || p.Str("parent_thread_id") != "" => "子任务", _ => "主任务"
        };
        string cwd=p.Str("cwd");
        return new(instance,thread,Safe.Project(cwd,posix),role,client,
            SessionFiles.ProjectKey(cwd,instance,posix));
    }

    public static Evidence? Rollout(JsonElement root,Identity owner,bool replay)
    {
        if (!Object(root) || !root.TryGetProperty("payload",out var p) || !Object(p) ||
            !DateTimeOffset.TryParse(root.Str("timestamp"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var at))
            return null;
        var tid=p.Str("thread_id");
        if(tid!="" && (Safe.Id(tid)=="" || tid!=owner.Thread))return null;
        string turn = Safe.Id(p.Str("turn_id"));
        string model = Safe.Model(p.Str("model"));
        switch(root.Str("type"))
        {
            case "turn_context":
                return new(owner,turn,at,Signal.Context,"turn_context",model,Effort:Safe.Id(p.Str("effort")),Replay:replay);
            case "token_usage_record":
                return new(owner,turn,at,Signal.Usage,"token_usage_record",model,
                           Response:Safe.Id(p.Str("response_id")),Replay:replay);
            case "event_msg":
                // No saved user/assistant/tool content can supply an inbound notification.
                Signal? kind = p.Str("type") switch {
                    "task_started" or "turn_started" => Signal.Start,
                    "task_complete" or "turn_completed" => Signal.End,
                    "turn_aborted" => Signal.Abort, _ => null
                };
                return kind.HasValue && turn != "" ? new(owner,turn,at,kind.Value,"event_msg",Replay:replay) : null;
            default: return null;
        }
    }

    public static Evidence? Diagnostic(string instance,string target,string level,string body,string thread,
                                      DateTimeOffset at,bool replay,string origin="SQLite")
    {
        if (target != "codex_core::session" || level is not ("INFO" or "WARN") ||
            body.Length > 16384 || body.Contains('\n') || body.Contains('\r')) return null;
        int pos = 0;
        Match span;
        while ((span = Span.Match(body,pos)).Success) pos += span.Length;
        var m = ModelReport.Match(body[pos..]);
        if (!m.Success) return null;
        bool same = !m.Groups["q"].Success;
        if (same != (level == "INFO")) return null;
        string server = Safe.Model(m.Groups["s"].Value);
        string requested = same ? server : Safe.Model(m.Groups["q"].Value);
        if (server == "" || requested == "" ||
            (!same && server.Equals(requested,StringComparison.OrdinalIgnoreCase))) return null;
        var ids = new Dictionary<string,string>();
        if (thread != "" && Safe.Id(thread) == "") return null;
        if (thread != "") ids["thread"] = thread;
        foreach (Match item in Field.Matches(body[..pos]))
        {
            string k = item.Groups["key"].Value.Split('_','.')[0];
            if (k == "conversation") k = "thread";
            string v = Safe.Id(item.Groups["value"].Value);
            if (v == "" || (ids.TryGetValue(k,out var old) && old != v)) return null;
            ids[k] = v;
        }
        var owner = new Identity(instance,ids.GetValueOrDefault("thread",""),"","未归属",origin);
        return new(owner,ids.GetValueOrDefault("turn",""),at,same ? Signal.Match : Signal.Different,
            origin,requested,server,Response:ids.GetValueOrDefault("response",""),Replay:replay);
    }

    public static Evidence? Tui(string instance,string line,bool replay)
    {
        if (line.Length > 16384 || !line.Contains("server reported model ",StringComparison.Ordinal)) return null;
        var m = TuiPrefix.Match(Ansi.Replace(line,""));
        if (!m.Success || !DateTimeOffset.TryParse(m.Groups["time"].Value,CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,out var at)) return null;
        return Diagnostic(instance,"codex_core::session",m.Groups["level"].Value,
            m.Groups["context"].Value+m.Groups["msg"].Value,"",at,replay,"TUI");
    }

    // Deliberately no file/pipe/rollout path into this decoder. Only an already connected,
    // subscribed client with a known peer may pass a received JSON-RPC notification.
    public static Evidence? AppServer(JsonElement msg,Identity connected,bool trustedInbound)
    {
        if (!trustedInbound || !Object(msg) || msg.Str("method") != "model/rerouted" ||
            msg.TryGetProperty("id",out _) || msg.TryGetProperty("type",out _) ||
            !msg.TryGetProperty("params",out var p) || !Object(p)) return null;
        string thread = Safe.Id(p.Str("threadId")), turn = Safe.Id(p.Str("turnId"));
        string from = Safe.Model(p.Str("fromModel")), to = Safe.Model(p.Str("toModel"));
        if (thread == "" || thread != connected.Thread || turn == "" || from == "" || to == "" ||
            p.Str("reason") == "") return null;
        return new(connected,turn,DateTimeOffset.UtcNow,Signal.Route,"App Server",from,to,
                   Reason:Safe.Id(p.Str("reason")));
    }

    public static Evidence? CliItem(JsonElement root,Identity run,string localTurn)
    {
        if (!Object(root) || root.Str("type") != "item.completed" ||
            !root.TryGetProperty("item",out var item) || !Object(item) || item.Str("type") != "error") return null;
        var match = CliMessage.Match(item.Str("message"));
        if (!match.Success) return null;
        string from = Safe.Model(match.Groups["from"].Value), to = Safe.Model(match.Groups["to"].Value);
        if (from == "" || to == "") return null;
        return new(run,localTurn,DateTimeOffset.Now,Signal.Route,"CLI JSONL",from,to,
                   Reason:Safe.Id(match.Groups["why"].Value));
    }
}

public sealed class CliInput(string runId)
{
    private string thread = "";
    private int number;
    private bool started;
    public Evidence? Parse(ReadOnlyMemory<byte> line)
    {
        try {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (!Parsing.Object(root)) return null;
            if (root.Str("type") == "thread.started") {
                thread = Safe.Id(root.Str("thread_id"));
                started = false;
                return null;
            }
            var identity = new Identity("CLI/"+runId,thread,"进程 "+Identity.Short(runId),"命令行","CLI");
            if (root.Str("type") == "turn.started") {
                number++; started=true;
                return new(identity,"local-"+number,DateTimeOffset.Now,Signal.Start,"CLI JSONL");
            }
            string turn = started ? "local-"+number : "";
            if (started && root.Str("type") is "turn.completed" or "turn.failed") {
                started = false;
                return new(identity,turn,DateTimeOffset.Now,
                    root.Str("type")=="turn.completed" ? Signal.End : Signal.Abort,"CLI JSONL");
            }
            return Parsing.CliItem(root,identity,turn);
        } catch (JsonException) { return null; }
    }
}
