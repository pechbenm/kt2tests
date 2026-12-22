using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var users = new ConcurrentDictionary<int, User>();
users[1] = new User(1, "Иван Петров", "ivan@example.com");
var lastId = 1;

app.MapGet("/users", () => users.Values.OrderBy(u => u.Id));

app.MapGet("/users/{id:int}", (int id) =>
    users.TryGetValue(id, out var user)
        ? Results.Ok(user)
        : Results.NotFound(new { error = "Пользователь не найден" }));

app.MapPost("/users", (NewUser input) =>
{
    if (string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.Email))
        return Results.BadRequest(new { error = "Укажите name и email" });

    var user = new User(Interlocked.Increment(ref lastId), input.Name, input.Email);
    users[user.Id] = user;
    return Results.Created($"/users/{user.Id}", user);
});

app.Run(builder.Configuration["urls"] ?? "http://localhost:5001");

record User(int Id, string Name, string Email);
record NewUser(string? Name, string? Email);
