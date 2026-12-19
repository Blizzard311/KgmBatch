using System;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

internal static class UpdateChecker
{
	private const string ReleasePath = "Blizzard311/KgmBatch/releases/";
	private const string Api = "https://api.github.com/repos/" + ReleasePath + "latest";
	private const string TagPrefix = "https://github.com/" + ReleasePath + "tag/";
	internal const string ReleasesPage = "https://github.com/" + ReleasePath + "latest";
	private const int TimeoutMs = 6000;

	[DataContract]
	private sealed class Release
	{
		[DataMember(Name = "tag_name", IsRequired = true)]
		public string Tag { get; set; }

		[DataMember(Name = "draft", IsRequired = true)]
		public bool IsDraft { get; set; }

		[DataMember(Name = "prerelease", IsRequired = true)]
		public bool IsPreview { get; set; }
	}

	private static HttpWebResponse Request(string url, string current)
	{
		var request = (HttpWebRequest)WebRequest.Create(url);
		request.UserAgent = "KgmBatch/" + current;
		request.Accept = url == Api ? "application/vnd.github+json" : "text/html";
		request.AllowAutoRedirect = false;
		request.KeepAlive = false;
		request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
		request.Timeout = request.ReadWriteTimeout = TimeoutMs;
		return (HttpWebResponse)request.GetResponse();
	}

	// Return the latest stable tag, or null if the check was inconclusive.
	internal static string Check(string current)
	{
		// Use TLS 1.2 on older Framework defaults. Leave OS-managed protocol selection intact.
		if (ServicePointManager.SecurityProtocol != 0)
			ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;

		try
		{
			using var response = Request(Api, current);
			if (response.StatusCode != HttpStatusCode.OK) return null;
			using var body = response.GetResponseStream();
			return StableTag(body);
		}
		catch (WebException ex)
		{
			ex.Response?.Close();
		}
		catch (IOException) { }

		// The public release page can still work when the anonymous API quota is exhausted.
		// Only inspect GitHub's redirect. Never follow a server-supplied URL.
		try
		{
			using var response = Request(ReleasesPage, current);
			return RedirectTag(response.StatusCode, response.Headers[HttpResponseHeader.Location]);
		}
		catch (WebException ex)
		{
			ex.Response?.Close();
			return null;
		}
	}

	internal static string RedirectTag(HttpStatusCode code, string location)
	{
		if (code != HttpStatusCode.Found || location == null ||
			!location.StartsWith(TagPrefix, StringComparison.Ordinal)) return null;
		string tag = location.Substring(TagPrefix.Length);
		return Parse(tag) == null ? null : tag;
	}

	internal static string StableTag(Stream body)
	{
		Release release;
		try
		{
			release = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(body);
		}
		catch (SerializationException) { return null; }

		if (release == null || release.IsDraft || release.IsPreview || Parse(release.Tag) == null) return null;
		return release.Tag;
	}

	internal static bool IsNewer(string tag, string current)
	{
		var installed = Parse(current);
		var latest = Parse(tag);
		return installed != null && latest != null && latest > installed;
	}

	private static Version Parse(string tag)
	{
		if (string.IsNullOrEmpty(tag)) return null;
		if (tag[0] == 'v' || tag[0] == 'V') tag = tag.Substring(1);
		foreach (char ch in tag)
			if (ch != '.' && (ch < '0' || ch > '9')) return null;
		if (!Version.TryParse(tag, out Version v)) return null;
		// GitHub tags v1.0, 1.0.0 and 1.0.0.0 denote the same release.
		return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
	}
}
