using CloudImpact.Core;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();
builder.Services.AddSingleton(sp => NpgsqlDataSource.Create(
    sp.GetRequiredService<IConfiguration>().GetConnectionString("CloudImpact")
    ?? "Host=localhost;Port=5432;Database=cloudimpact;Username=postgres;Password=123456"));
builder.Services.AddScoped<IImpactQuery, PostgresImpactQuery>();
var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.DocumentTitle = "CloudImpact API";
        options.SwaggerEndpoint("../openapi/v1.json", "CloudImpact API v1");
        options.EnableFilter();
        options.DisplayRequestDuration();
    });
    app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
}

app.MapGet("/api/v1/topologies/{version}/impact/{resourceId}",
    async (string version, string resourceId, IImpactQuery query, CancellationToken ct) =>
    {
        var impacts = await query.FindAsync(version, resourceId, ct);
        return impacts is null ? Results.NotFound() : Results.Ok(impacts);
    })
    .WithName("GetImpact")
    .WithTags("Impact")
    .WithSummary("Tìm các dịch vụ bị ảnh hưởng và đường phụ thuộc ngắn nhất.")
    .WithDescription("Thử version = v1 và resourceId = db-core để xem 3 dịch vụ. " +
        "Với partner-api, kết quả là mảng rỗng. Phiên bản hoặc tài nguyên không tồn tại trả về 404.")
    .Produces<Impact[]>()
    .Produces(StatusCodes.Status404NotFound);

app.Run();

public partial class Program { }
