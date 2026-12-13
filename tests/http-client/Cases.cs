using System;
using System.Net;
using System.Text;

public static class HttpClientChecks
{
    public static int Run()
    {
        using var request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1/test");
        request.KeepAlive = false;
        using var response = (HttpWebResponse)request.GetResponse();
        using var stream = response.GetResponseStream();
        var bytes = new byte[64];
        int total = 0, count;
        while ((count = stream.Read(bytes, total, bytes.Length - total)) > 0)
            total += count;
        if (total != 11 || response.ContentLength != 11 || response.StatusCode != HttpStatusCode.OK)
            return 1;
        return Encoding.UTF8.GetString(bytes, 0, total) == "hello world" ? 255 : 2;
    }
}
