using System;
using System.IO;
using System.Threading.Tasks;
using System.Xml;

namespace NexusStudio.Setup;

/// <summary>The Android SDK license text, taken from Google's own package repository.</summary>
internal static class AndroidLicense
{
    public const string Url = "https://developer.android.com/studio/terms";
    private const string Repository = "https://dl.google.com/android/repository/repository2-3.xml";

    /// <summary>Null when the text cannot be fetched; the caller then shows the link.</summary>
    public static async Task<string?> Fetch()
    {
        string xml;
        try
        {
            xml = await Net.GetString(Repository).ConfigureAwait(false);
        }
        catch (SetupException)
        {
            return null;
        }

        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "license" && reader.GetAttribute("id") == "android-sdk-license")
                {
                    return reader.ReadElementContentAsString().Trim();
                }
            }
        }
        catch (XmlException)
        {
            return null;
        }

        return null;
    }
}
