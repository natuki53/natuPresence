using System;
using System.Collections.Generic;
using System.Linq;

namespace Natu.Presence.Discord
{
    /// <summary>Discord に送る内容そのもの。画面のプレビューにも同じものを使う。</summary>
    internal sealed class PresenceActivity
    {
        public string ApplicationName;
        public string Details;
        public string State;
        public string LargeImage;
        public string LargeText;
        public string SmallImage;
        public string SmallText;
        public long? StartedUtcMs;
        public List<KeyValuePair<string, string>> Buttons = new List<KeyValuePair<string, string>>();

        public Dictionary<string, object> ToPayload()
        {
            var payload = new Dictionary<string, object> { ["type"] = 0, ["instance"] = false };
            Add(payload, "name", ApplicationName);
            Add(payload, "details", Details);
            Add(payload, "state", State);
            if (StartedUtcMs is long started) payload["timestamps"] = new Dictionary<string, object> { ["start"] = started };
            var assets = new Dictionary<string, object>();
            Add(assets, "large_image", LargeImage);
            Add(assets, "large_text", LargeText);
            Add(assets, "small_image", SmallImage);
            Add(assets, "small_text", SmallText);
            if (assets.Count > 0) payload["assets"] = assets;
            if (Buttons.Count > 0)
                payload["buttons"] = Buttons.Select(b => (object)new Dictionary<string, object> { ["label"] = b.Key, ["url"] = b.Value }).ToList();
            return payload;
        }

        /// <summary>同じ内容を送り直さないための比較用の値。</summary>
        public string Signature => Json.Serialize(ToPayload());

        private static void Add(Dictionary<string, object> map, string key, string value)
        {
            if (value != null) map[key] = value;
        }
    }

    /// <summary>Discord RPC のコマンドを組み立てる。使うのは SET_ACTIVITY だけで、認証情報は扱わない。</summary>
    internal static class RpcMessages
    {
        public static string Handshake(string applicationId) =>
            Json.Serialize(new Dictionary<string, object> { ["v"] = 1, ["client_id"] = applicationId });

        /// <param name="activity">null なら表示を解除する。</param>
        public static string SetActivity(PresenceActivity activity, int processId, string nonce)
        {
            var args = new Dictionary<string, object> { ["pid"] = processId };
            // 解除するときは activity の項目自体を省く（Discord 公式の discord-rpc と同じ形式）。
            if (activity != null) args["activity"] = activity.ToPayload();
            return Json.Serialize(new Dictionary<string, object> { ["cmd"] = "SET_ACTIVITY", ["args"] = args, ["nonce"] = nonce });
        }

        public static string NewNonce() => Guid.NewGuid().ToString("N");
    }
}
