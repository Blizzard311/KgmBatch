using System;
using System.IO;
using System.Text;

internal static class UpdateChecks
{
	private static void Expect(string json, string expected = null)
	{
		using var body = new MemoryStream(Encoding.UTF8.GetBytes(json));
		string result = UpdateChecker.NewerRelease(body, "1.9.0");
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
		Console.WriteLine("PASS release comparison, preview filtering and malformed responses");
	}
}
