using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;

// Автотесты: сами запускают оба сервиса на портах 5101 и 5102.
Console.OutputEncoding = Encoding.UTF8;

var root = new DirectoryInfo(AppContext.BaseDirectory);
while (root != null && !Directory.Exists(Path.Combine(root.FullName, "UserService")))
    root = root.Parent;
if (root == null) throw new Exception("Не найдена папка решения");

const string usersUrl = "http://127.0.0.1:5101";
using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
var order = new { userId = 1, product = "Ноутбук", quantity = 1 };
int failed = 0;
Process? users = null, orders = null;

try
{
    users = Start("UserService", usersUrl);
    orders = Start("OrderService", "http://127.0.0.1:5102");
    await WaitFor(usersUrl + "/users");
    await WaitFor("http://127.0.0.1:5102/orders");

    using var created = await client.PostAsJsonAsync("http://127.0.0.1:5102/orders", order);
    var body = await created.Content.ReadAsStringAsync();
    Check("Сервис заказов получает данные пользователя",
        created.StatusCode == HttpStatusCode.Created && body.Contains("ivan@example.com"),
        $"статус {(int)created.StatusCode}");

    var timer = Stopwatch.StartNew();
    using var fetched = await client.GetAsync("http://127.0.0.1:5102/orders/1");
    timer.Stop();
    var between = long.Parse(fetched.Headers.GetValues("X-User-Service-Ms").First());
    Check("Время запроса между сервисами меньше 500 мс",
        fetched.IsSuccessStatusCode && between < 500, $"{between} мс");
    Check("Общее время ответа меньше 1000 мс",
        timer.ElapsedMilliseconds < 1000, $"{timer.ElapsedMilliseconds} мс");

    Stop(users);
    users = null;
    using var down = await client.GetAsync("http://127.0.0.1:5102/orders/1");
    Check("UserService остановлен: ответ 503",
        down.StatusCode == HttpStatusCode.ServiceUnavailable, $"статус {(int)down.StatusCode}");

    // "Зависший" сервис: порт принимает соединение, но не отвечает
    var silent = new TcpListener(IPAddress.Loopback, 5101);
    silent.Start();
    timer.Restart();
    using var hung = await client.PostAsJsonAsync("http://127.0.0.1:5102/orders", order);
    timer.Stop();
    silent.Stop();
    Check("UserService не отвечает: 503 по таймауту",
        hung.StatusCode == HttpStatusCode.ServiceUnavailable && timer.ElapsedMilliseconds < 4000,
        $"статус {(int)hung.StatusCode}, {timer.ElapsedMilliseconds} мс");
}
finally
{
    Stop(users);
    Stop(orders);
}

Console.WriteLine(failed == 0 ? "\nВсе тесты пройдены" : $"\nНе пройдено: {failed}");
return failed == 0 ? 0 : 1;

void Check(string name, bool ok, string details)
{
    if (!ok) failed++;
    Console.WriteLine($"[{(ok ? "OK" : "FAIL")}] {name} ({details})");
}

Process Start(string name, string url)
{
    var dll = Path.Combine(root.FullName, name, "bin", "Debug", "net8.0", name + ".dll");
    if (!File.Exists(dll)) throw new Exception("Сначала выполните dotnet build: нет " + dll);
    var info = new ProcessStartInfo("dotnet", $"\"{dll}\" --urls {url} --Logging:LogLevel:Default=None")
    {
        UseShellExecute = false,
        WorkingDirectory = Path.GetDirectoryName(dll)!
    };
    info.Environment["USERS_URL"] = usersUrl;
    return Process.Start(info)!;
}

async Task WaitFor(string url)
{
    for (int i = 0; i < 50; i++)
    {
        try { (await client.GetAsync(url)).EnsureSuccessStatusCode(); return; }
        catch (HttpRequestException) { await Task.Delay(200); }
    }
    throw new Exception("Сервис не запустился: " + url);
}

void Stop(Process? p)
{
    if (p is { HasExited: false }) { p.Kill(true); p.WaitForExit(); }
}
