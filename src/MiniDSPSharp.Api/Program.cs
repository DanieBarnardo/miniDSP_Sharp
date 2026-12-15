var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

if (args.Contains("--smoke-test"))
{
    app.Urls.Clear();
    app.Urls.Add("http://127.0.0.1:0");
    await app.StartAsync();
    using var client = new HttpClient();
    Console.WriteLine(await client.GetStringAsync(app.Urls.Single() + "/health"));
    await app.StopAsync();
    return;
}

app.Run();
