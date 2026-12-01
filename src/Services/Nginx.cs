using System.Text;

namespace WslDashboard.Services;

public sealed record NginxListen(string Port, bool Ssl);

/// <summary>Where nginx passes the request: Kind is fastcgi / proxy / uwsgi / grpc.</summary>
public sealed record NginxBackend(string Kind, string Target, string Detail);

/// <summary>One server { } block of the nginx configuration.</summary>
public sealed class NginxSite
{
    public string File { get; init; } = "";
    public List<string> Names { get; } = [];
    public List<NginxListen> Listens { get; } = [];
    public string Root { get; set; } = "";
    public string? LocationRoot { get; set; }
    public string Return { get; set; } = "";
    /// <summary>Path of the ssl_certificate file ("" for plain http sites).</summary>
    public string Certificate { get; set; } = "";
    public List<NginxBackend> Backends { get; } = [];
}

/// <summary>Parses the output of "nginx -T" (the full configuration with all includes).</summary>
public static class Nginx
{
    private const string FileMarker = "# configuration file ";

    public static List<NginxSite> Parse(IEnumerable<string> lines)
    {
        var sites = new List<NginxSite>();
        var upstreams = new Dictionary<string, List<string>>();
        var stack = new Stack<string>();
        var words = new List<string>();
        var word = new StringBuilder();
        var quote = '\0';
        var file = "";

        NginxSite? site = null;
        var siteDepth = 0;
        string? upstream = null;
        var upstreamDepth = 0;

        void Flush()
        {
            if (word.Length == 0) return;
            words.Add(word.ToString());
            word.Clear();
        }

        void Statement()
        {
            if (words.Count > 0) Directive(words[0], words.Count > 1 ? words[1] : "");
            words.Clear();
        }

        void Directive(string name, string arg)
        {
            if (upstream != null)
            {
                if (name == "server" && arg.Length > 0) upstreams[upstream].Add(arg);
                return;
            }
            if (site == null) return;

            switch (name)
            {
                case "listen":
                    var listen = new NginxListen(NormalizePort(arg), words.Skip(2).Contains("ssl"));
                    var same = site.Listens.FindIndex(l => l.Port == listen.Port);
                    if (same < 0) site.Listens.Add(listen);
                    else if (listen.Ssl) site.Listens[same] = listen;
                    break;
                case "server_name":
                    site.Names.AddRange(words.Skip(1));
                    break;
                case "root":
                    if (stack.Count == siteDepth) site.Root = arg;
                    else site.LocationRoot ??= arg;
                    break;
                case "ssl_certificate":
                    if (site.Certificate.Length == 0) site.Certificate = arg;
                    break;
                case "return":
                    if (stack.Count == siteDepth) site.Return = string.Join(" ", words.Skip(1));
                    break;
                case "proxy_pass" or "fastcgi_pass" or "uwsgi_pass" or "grpc_pass":
                    if (site.Backends.All(b => b.Target != arg))
                        site.Backends.Add(new NginxBackend(name[..^5], arg, ""));
                    break;
            }
        }

        void Open()
        {
            var name = words.Count > 0 ? words[0] : "";
            stack.Push(name);
            if (name == "server" && site == null && upstream == null)
            {
                site = new NginxSite { File = file };
                siteDepth = stack.Count;
            }
            else if (name == "upstream" && words.Count > 1 && site == null)
            {
                upstream = words[1];
                upstreams[upstream] = [];
                upstreamDepth = stack.Count;
            }
            words.Clear();
        }

        void Close()
        {
            words.Clear();
            if (stack.Count > 0) stack.Pop();
            if (site != null && stack.Count < siteDepth)
            {
                if (site.Root.Length == 0) site.Root = site.LocationRoot ?? "";
                if (site.Listens.Count == 0) site.Listens.Add(new NginxListen(":80", false));
                sites.Add(site);
                site = null;
            }
            if (upstream != null && stack.Count < upstreamDepth) upstream = null;
        }

        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            if (quote == '\0' && trimmed.StartsWith(FileMarker))
            {
                file = trimmed[FileMarker.Length..].TrimEnd(':', ' ', '\r');
                continue;
            }

            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quote != '\0')
                {
                    if (c == '\\' && i + 1 < line.Length) word.Append(line[++i]);
                    else if (c == quote) quote = '\0';
                    else word.Append(c);
                    continue;
                }

                if (c == '#' && word.Length == 0) break; // comment until the end of the line
                if (c is '"' or '\'') quote = c;
                else if (c == '\\' && i + 1 < line.Length) word.Append(line[++i]);
                else if (c == '$' && i + 1 < line.Length && line[i + 1] == '{')
                {
                    // a ${name} variable: the braces are not a block here
                    var end = line.IndexOf('}', i);
                    if (end < 0) end = line.Length - 1;
                    word.Append(line, i, end - i + 1);
                    i = end;
                }
                else if (char.IsWhiteSpace(c)) Flush();
                else if (c == ';') { Flush(); Statement(); }
                else if (c == '{') { Flush(); Open(); }
                else if (c == '}') { Flush(); Close(); }
                else word.Append(c);
            }
            if (quote == '\0') Flush();
        }

        // proxy_pass http://upstream_name -> show which servers are behind it
        foreach (var s in sites)
            for (var i = 0; i < s.Backends.Count; i++)
            {
                var b = s.Backends[i];
                var host = b.Target;
                var scheme = host.IndexOf("://", StringComparison.Ordinal);
                if (scheme >= 0) host = host[(scheme + 3)..];
                host = host.Split('/', ':')[0];
                if (upstreams.TryGetValue(host, out var servers) && servers.Count > 0)
                    s.Backends[i] = b with { Detail = string.Join(", ", servers) };
            }

        return sites;
    }

    /// <summary>"81", "[::]:81", "*:81", "0.0.0.0:81" -> ":81"; a specific address is kept as is.</summary>
    private static string NormalizePort(string arg)
    {
        if (arg.Length == 0) return ":80";
        if (arg.StartsWith("unix:")) return arg;
        if (arg.All(char.IsDigit)) return ":" + arg;

        var i = arg.LastIndexOf(':');
        if (i < 0 || arg.EndsWith(']')) return arg + ":80";
        var host = arg[..i];
        return host is "*" or "0.0.0.0" or "[::]" ? ":" + arg[(i + 1)..] : arg;
    }
}
