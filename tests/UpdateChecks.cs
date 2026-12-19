using System;
using System.IO;
using System.Net;
using System.Text;

internal static class UpdateChecks
{
	private static void Expect(string json, string expected = null)
	{
		using var body = new MemoryStream(Encoding.UTF8.GetBytes(json));
		string tag = UpdateChecker.StableTag(body);
		string result = UpdateChecker.IsNewer(tag, "1.9.0") ? tag : null;
		if (result != expected) throw new Exception($"Unexpected update {result ?? "(none)"} for {json}");
	}

	private static string Stable(string tag) =>
		"{\"draft\":false,\"prerelease\":false,\"tag_name\":\"" + tag + "\"}";

	private static void Main()
	{
		foreach (string tag in new[] { "v1.10", "V1.9.1", "1.9.0.1", "v2.0.0" })
			Expect(Stable(tag), tag);
		foreach (string tag in new[] { "v0.99.0", "v1.9", "1.9.0", "v1.9.0.0", "v2", "v2.0-rc1",
			"vv2.0", " 2.0", "v2.0.0.0.1", "2.0+build", "v2147483648.0", "" })
			Expect(Stable(tag));

		Expect(@"{""tag_name"":""v2.0"",""draft"":true,""prerelease"":false}");
		Expect(@"{""tag_name"":""v2.0"",""draft"":false,""prerelease"":true}");
		Expect(@"{""tag_name"":""v2.0""}");
		Expect(@"{""draft"":false,""prerelease"":false}");
		Expect("null");
		Expect("{broken");
		Expect("");
		const string prefix = "https://github.com/Blizzard311/KgmBatch/releases/tag/";
		if (UpdateChecker.RedirectTag(HttpStatusCode.Found, prefix + "v1.0.1") != "v1.0.1" ||
			UpdateChecker.RedirectTag(HttpStatusCode.OK, prefix + "v1.0.1") != null)
			throw new Exception("Invalid status handling for the official release page");
		foreach (string url in new[] { null, "", prefix, prefix + "v1.0.1-rc1", prefix + "v1.0.1?extra",
			prefix + "v1.0.1/redirect", prefix.Replace("Blizzard311", "someone") + "v1.0.1",
			prefix.Replace("github.com", "github.com.invalid") + "v1.0.1" })
			if (UpdateChecker.RedirectTag(HttpStatusCode.Found, url) != null)
				throw new Exception("Unexpected redirect accepted: " + url);

		using var release = new MemoryStream(Encoding.UTF8.GetBytes(Stable("v1.1")));
		string latest = UpdateChecker.StableTag(release);
		if (latest != "v1.1" || !UpdateChecker.IsNewer(latest, "1.0.0") ||
			!UpdateChecker.IsNewer(latest, "1.0.1") || UpdateChecker.IsNewer(latest, "1.1") ||
			UpdateChecker.IsNewer(latest, "1.1.0.0") || UpdateChecker.IsNewer(latest, "1.2"))
			throw new Exception("Incorrect upgrade decision");
		Console.WriteLine("PASS release comparison, preview filtering, malformed responses and fallback links");
	}
}
