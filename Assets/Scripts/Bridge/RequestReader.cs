using System;
using System.Collections.Generic;
using PersonalAI.Actions;
using PersonalAI.World;
using UnityEngine;

namespace PersonalAI.Bridge
{
    // Turns a line of JSON into a question or a request to Kei, and what comes of it into another line. It decides nothing itself.
    // The format is described in docs/design.md, 5.2.
    internal sealed class RequestReader
    {
        [Serializable]
        private sealed class Request
        {
            public int schema_version;
            public string request_id, session_id, op, action_id, type, target_id;
            public Parameters parameters;
        }

        [Serializable]
        private sealed class Parameters
        {
            public int keys;
        }

        private readonly ActionExecutor executor;
        private readonly WorldObserver world;
        // What was asked for with an ID that was accepted. Whoever did not get the answer sends the same again.
        private readonly Dictionary<string, (string, string, int)> asked = new Dictionary<string, (string, string, int)>();

        public RequestReader(ActionExecutor executor)
        {
            this.executor = executor;
            world = new WorldObserver(executor);
        }

        // Null when the line is no JSON object, for example because a browser has come here.
        public string Answer(string line)
        {
            Request request;
            try
            {
                request = JsonUtility.FromJson<Request>(line);
            }
            catch (ArgumentException)
            {
                return null;
            }
            if (request == null) return null;
            var answer = new Dictionary<string, object> { ["request_id"] = Text(request.request_id), ["session_id"] = world.Session };
            string error;
            try
            {
                error = Fill(answer, request);
            }
            catch (Exception problem)
            {
                Debug.LogException(problem);
                error = "InternalError";
            }
            answer["ok"] = error == null;
            if (error != null) answer["error"] = error;
            return JsonText.Write(answer);
        }

        // Returns why it cannot be answered, or null. An action that is rejected has been answered.
        private string Fill(Dictionary<string, object> answer, Request request)
        {
            if (request.schema_version != WorldState.SchemaVersion) return "UnsupportedVersion";
            if (request.op == "state")
            {
                answer["state"] = world.Look().Fields();
                return null;
            }
            if (request.op != "act" && request.op != "result" && request.op != "cancel") return "UnknownOperation";
            // It was thought out for a room that is no longer there, and so are the IDs.
            if (request.session_id != world.Session) return "WrongSession";
            string id = Text(request.action_id);
            if (request.op == "act")
            {
                answer["action"] = Act(id, Text(request.type), Text(request.target_id), request.parameters?.keys ?? 0);
                return null;
            }
            if (request.op == "cancel" && executor.Find(id, out var running) && running.Running)
                // Some movements are always finished. Then this is false, and the action goes on.
                answer["cancelling"] = executor.CurrentLook == id ? executor.CancelLook() : executor.CurrentAction == id && executor.Cancel();
            if (!executor.Find(id, out var record)) return "UnknownActionId";
            answer["action"] = WorldState.Fields(record);
            return null;
        }

        private Dictionary<string, object> Act(string id, string type, string target, int keys)
        {
            var wanted = (type, target, keys);
            // It is not done twice.
            if (id != null && asked.TryGetValue(id, out var before) && before == wanted && executor.Find(id, out var record)) return WorldState.Fields(record);
            var result = executor.Request(id, type, target, keys);
            if (result.Status == ActionStatus.Accepted) asked[id] = wanted;
            return WorldState.Fields(result);
        }

        // Unity reads null as an empty text.
        private static string Text(string words) => string.IsNullOrEmpty(words) ? null : words;
    }
}
