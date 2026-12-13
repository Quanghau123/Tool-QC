using System.Text.Json;
using System.Text.Json.Nodes;
using AutoTest.Abstractions;

namespace AutoTest.Core;

public sealed record FuzzMutation(
    string CaseId,
    string StepName,
    string Field,
    string Category,
    string Method,
    string Path,
    JsonElement? Body);

/// <summary>
/// Generates deterministic boundary, injection, and malformed-input mutations from seed HTTP steps.
/// Logic: Mutates JSON body fields and query/path parameters without requiring LLM tokens.
/// Warning: Fuzz mutations must only run against non-production environments guarded by RunnerEngine/Safety.
/// </summary>
public static class ApiFuzzMutator
{
    private static readonly (string Label, JsonNode? Value)[] StringMutations =
    [
        ("empty", JsonValue.Create(string.Empty)),
        ("whitespace", JsonValue.Create("   ")),
        ("null", null),
        ("long-10k", JsonValue.Create(new string('A', 10000))),
        ("sqli", JsonValue.Create("' OR 1=1 --")),
        ("xss", JsonValue.Create("<script>alert(1)</script>")),
        ("traversal", JsonValue.Create("../../etc/passwd")),
    ];

    private static readonly (string Label, JsonNode? Value)[] NumberMutations =
    [
        ("zero", JsonValue.Create(0)),
        ("negative", JsonValue.Create(-1)),
        ("huge-negative", JsonValue.Create(-999999999)),
        ("int-max", JsonValue.Create(int.MaxValue)),
        ("fraction", JsonValue.Create(0.0001m)),
        ("null", null),
    ];

    public static IReadOnlyList<FuzzMutation> Generate(IReadOnlyList<CaseSpec> cases, int maxMutationsPerCase = 40)
    {
        List<FuzzMutation> mutations = [];
        foreach (CaseSpec test in cases)
        {
            int generatedForCase = 0;
            foreach (StepSpec step in test.Steps)
            {
                if (step.Request is null || step.Request.Database is not null || step.Request.Redis is not null
                    || step.Request.Elasticsearch is not null || step.Request.Mqtt is not null || step.Request.HttpStub is not null)
                    continue;

                string method = step.Request.Method ?? "GET";
                string path = step.Request.Path ?? "/";

                if (step.Request.Body is { ValueKind: JsonValueKind.Object } body)
                {
                    foreach (JsonProperty prop in body.EnumerateObject())
                    {
                        foreach ((string label, JsonNode? mutatedVal) in MutationsForProperty(prop.Name, prop.Value))
                        {
                            if (generatedForCase >= maxMutationsPerCase) break;
                            JsonNode? clone = JsonNode.Parse(body.GetRawText());
                            if (clone is JsonObject obj)
                            {
                                obj[prop.Name] = mutatedVal?.DeepClone();
                                using JsonDocument doc = JsonDocument.Parse(obj.ToJsonString());
                                mutations.Add(new(test.Id, step.Name, prop.Name, label, method, path, doc.RootElement.Clone()));
                                generatedForCase++;
                            }
                        }
                        if (generatedForCase >= maxMutationsPerCase) break;
                    }
                }

                // Also probe query/path boundaries when no JSON body exists (e.g. GET /items?page=1).
                if (path.Contains('?', StringComparison.Ordinal) && generatedForCase < maxMutationsPerCase)
                {
                    int qIndex = path.IndexOf('?', StringComparison.Ordinal);
                    string basePath = path[..qIndex];
                    string[] pairs = path[(qIndex + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < pairs.Length && generatedForCase < maxMutationsPerCase; i++)
                    {
                        string[] kv = pairs[i].Split('=', 2);
                        string key = kv[0];
                        foreach (string badVal in new[] { "-1", "0", "999999", "' OR 1=1--" })
                        {
                            if (generatedForCase >= maxMutationsPerCase) break;
                            string[] mutatedPairs = (string[])pairs.Clone();
                            mutatedPairs[i] = $"{key}={Uri.EscapeDataString(badVal)}";
                            mutations.Add(new(test.Id, step.Name, $"query:{key}", badVal, method, $"{basePath}?{string.Join('&', mutatedPairs)}", null));
                            generatedForCase++;
                        }
                    }
                }
            }
        }
        return mutations;
    }

    private static IEnumerable<(string Label, JsonNode? Value)> MutationsForProperty(string name, JsonElement value)
    {
        if (name.EndsWith("Id", StringComparison.OrdinalIgnoreCase) || name.Equals("id", StringComparison.OrdinalIgnoreCase))
        {
            yield return ("empty-guid", JsonValue.Create(Guid.Empty.ToString()));
            yield return ("invalid-id", JsonValue.Create("not-a-valid-id"));
            yield return ("negative-id", JsonValue.Create(-1));
            yield return ("null", null);
            yield break;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                foreach (var item in NumberMutations) yield return item;
                break;
            case JsonValueKind.String:
                foreach (var item in StringMutations) yield return item;
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
                yield return ("null", null);
                yield return ("wrong-type-string", JsonValue.Create("invalid-bool"));
                break;
            case JsonValueKind.Array:
                yield return ("empty-array", new JsonArray());
                yield return ("null", null);
                break;
        }
    }
}
