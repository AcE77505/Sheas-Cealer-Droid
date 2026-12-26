using System;
using System.Net.Http;
using System.Threading.Tasks;

namespace Ona_Core;

// 上游把 Ona-Core 作为外部 DLL（..\Ona-Core\bin\Release\net8.0\Ona-Core.dll）引用，
// 但该工程未公开。这里按调用点实际用到的唯一符号补一个最小等价实现：
//   Http.GetAsync<T>(string url, HttpClient client)  → T 为 string 时取回响应正文
public static class Http
{
    public static async Task<T> GetAsync<T>(string url, HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(client);

        using HttpResponseMessage response = await client
            .GetAsync(url, HttpCompletionOption.ResponseContentRead)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

        if (typeof(T) == typeof(string))
            return (T)(object)text;

        throw new NotSupportedException($"Http.GetAsync<{typeof(T)}> is not implemented.");
    }
}
