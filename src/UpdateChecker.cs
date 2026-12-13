using System;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

internal static class UpdateChecker
{
	private const string ReleasePath = "Blizzard311/KgmBatch/releases/latest";
	private const string Api = "https://api.github.com/repos/" + ReleasePath;
	internal const string ReleasesPage = "https://github.com/" + ReleasePath;
	internal const int TimeoutMs = 3000;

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

	internal static string Check(string current)
	{
		// Use TLS 1.2 on older Framework defaults. Leave OS-managed protocol selection intact.
		if (ServicePointManager.SecurityProtocol != 0)
			ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;

		var request = (HttpWebRequest)WebRequest.Create(Api);
		request.UserAgent = "KgmBatch/" + current;
		request.Accept = "application/vnd.github+json";
		request.AllowAutoRedirect = false;
		request.KeepAlive = false;
		request.Timeout = request.ReadWriteTimeout = TimeoutMs;
		try
		{
			using var response = (HttpWebResponse)request.GetResponse();
			if (response.StatusCode != HttpStatusCode.OK) return null;
			using var body = response.GetResponseStream();
			return NewerRelease(body, current);
		}
		catch (WebException ex)
		{
			ex.Response?.Close();
			return null;
		}
	}

	internal static string NewerRelease(Stream body, string current)
	{
		Release release;
		try
		{
			release = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(body);
		}
		catch (SerializationException) { return null; }

		if (release == null || release.IsDraft || release.IsPreview) return null;
		var installed = Parse(current);
		var latest = Parse(release.Tag);
		return installed != null && latest != null && latest > installed ? release.Tag : null;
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
