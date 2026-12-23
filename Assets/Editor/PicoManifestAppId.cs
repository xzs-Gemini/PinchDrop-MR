using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using UnityEditor.Android;

public sealed class PicoManifestAppId : IPostGenerateGradleAndroidProject
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

    // Run after PICO's platform and XR manifest processors.
    public int callbackOrder => 10001;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        var manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
        var manifest = new XmlDocument { PreserveWhitespace = true };
        manifest.Load(manifestPath);
        var namespaces = new XmlNamespaceManager(manifest.NameTable);
        namespaces.AddNamespace("android", AndroidNamespace);

        var appId = KeepLatestMetadata(manifest, namespaces, "pvr.app.id");
        if (appId == null) return;
        KeepLatestMetadata(manifest, namespaces, "use_record_highlight_feature");

        string value = appId.GetAttribute("value", AndroidNamespace);
        if (ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            // AAPT otherwise coerces a long numeric ID to a float. It decodes
            // this escape when writing the binary manifest's string pool.
            string firstDigit = ((int)value[0]).ToString("x4", CultureInfo.InvariantCulture);
            appId.SetAttribute("value", AndroidNamespace, "\\u" + firstDigit + value.Substring(1));
        }
        manifest.Save(manifestPath);
    }

    private static XmlElement KeepLatestMetadata(XmlDocument manifest, XmlNamespaceManager namespaces, string name)
    {
        // PICO appends these elements on each incremental build.
        var elements = manifest.SelectNodes(
            $"/manifest/application/meta-data[@android:name='{name}']", namespaces).Cast<XmlElement>().ToArray();
        foreach (var previous in elements.Take(elements.Length - 1))
            previous.ParentNode.RemoveChild(previous);
        return elements.LastOrDefault();
    }
}
