using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;

var builder = WebApplication.CreateBuilder(args);
var usersUrl = builder.Configuration["USERS_URL"] ?? "http://localhost:5001";
builder.Services.AddHttpClient("users", c =>
{
    c.BaseAddress = new Uri(usersUrl);
    c.Timeout = TimeSpan.FromSeconds(2);
});
var app = builder.Build();

var orders = new ConcurrentDictionary<int, Order>();
var lastId = 0;

// Запрос пользователя у UserService. Status: 200, 404 или 503.
async Task<(int Status, User? User)> GetUser(int id, IHttpClientFactory factory, HttpContext context)
{
    var timer = Stopwatch.StartNew();
    try
    {
        using var response = await factory.CreateClient("users").GetAsync($"/users/{id}");
        if (response.StatusCode == HttpStatusCode.NotFound) return (404, null);
        if (!response.IsSuccessStatusCode) return (503, null);
        return (200, await response.Content.ReadFromJsonAsync<User>());
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        app.Logger.LogWarning("UserService недоступен: {Message}", e.Message);
        return (503, null);
    }
    finally
    {
        context.Response.Headers["X-User-Service-Ms"] = timer.ElapsedMilliseconds.ToString();
    }
}

IResult UserError(int status) => status == 404
    ? Results.NotFound(new { error = "Пользователь не найден" })
    : Results.Json(new { error = "Сервис пользователей недоступен" }, statusCode: 503);

app.MapGet("/orders", () => orders.Values.OrderBy(o => o.Id));

app.MapGet("/orders/{id:int}", async (int id, IHttpClientFactory factory, HttpContext context) =>
{
    if (!orders.TryGetValue(id, out var order))
        return Results.NotFound(new { error = "Заказ не найден" });
    var (status, user) = await GetUser(order.UserId, factory, context);
    return status == 200 ? Results.Ok(new { order, user }) : UserError(status);
});

app.MapPost("/orders", async (NewOrder input, IHttpClientFactory factory, HttpContext context) =>
{
    if (string.IsNullOrWhiteSpace(input.Product) || input.Quantity <= 0)
        return Results.BadRequest(new { error = "Укажите product и quantity больше 0" });

    var (status, user) = await GetUser(input.UserId, factory, context);
    if (status != 200) return UserError(status);

    var order = new Order(Interlocked.Increment(ref lastId), input.UserId, input.Product, input.Quantity);
    orders[order.Id] = order;
    return Results.Created($"/orders/{order.Id}", new { order, user });
});

app.Run(builder.Configuration["urls"] ?? "http://localhost:5002");

record User(int Id, string Name, string Email);
record Order(int Id, int UserId, string Product, int Quantity);
record NewOrder(int UserId, string? Product, int Quantity);
