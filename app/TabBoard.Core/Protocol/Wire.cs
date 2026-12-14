using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TabBoard.Core.Protocol;

/// <summary>Constants and message builders of the TabBoard wire protocol (see docs/PROTOCOL.md).</summary>
public static class Wire
{
    public const int ProtocolVersion = 1;
    public const int DefaultPort = 47821;
    public const int DiscoveryPort = 47820;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static class Actions
    {
        public const string WorkspaceOpen = "workspace.open";
        public const string TerminalFocus = "terminal.focus";
        public const string TerminalRead = "terminal.read";
        public const string AgentReply = "agent.reply";
        public const string AgentLaunch = "agent.launch";
        public const string AgentResume = "agent.resume";
        public const string AutomationRun = "automation.run";
    }

    /// <summary>hex(HMAC-SHA256(key: token, message: nonce)), lower case: what <c>auth</c> sends.</summary>
    public static string Proof(string token, string nonce)
    {
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(nonce));
        return Convert.ToHexStringLower(mac);
    }

    public static string Auth(string deviceId, string token, string nonce) =>
        new JsonObject { ["t"] = "auth", ["v"] = ProtocolVersion, ["deviceId"] = deviceId, ["proof"] = Proof(token, nonce) }.ToJsonString();

    public static string Pair(string deviceId, string deviceName, string code) =>
        new JsonObject { ["t"] = "pair", ["v"] = ProtocolVersion, ["deviceId"] = deviceId, ["deviceName"] = deviceName, ["code"] = code }.ToJsonString();

    public static string Action(string id, string name, JsonObject parameters) =>
        new JsonObject { ["t"] = "action", ["id"] = id, ["name"] = name, ["params"] = parameters }.ToJsonString();

    public static string Resync() => """{"t":"resync"}""";
}
