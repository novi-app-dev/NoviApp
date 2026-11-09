using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<TaxiDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("TaxiDb"))
    .UseSnakeCaseNamingConvention());

builder.Services.AddSingleton<PhoneNormalizer>();
builder.Services.AddScoped<CallerInfoService>();
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddHostedService<CallRetentionService>();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DbConflictExceptionHandler>();
builder.Services.AddRouting(o => o.LowercaseUrls = true);
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

// Docker / local dev: create or upgrade the database on startup.
// Production should apply migrations as a separate deployment step instead.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<TaxiDbContext>().Database.Migrate();
}

app.UseExceptionHandler();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // interactive API page at /swagger; the root URL opens it
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "TaxiDispatch API"));
    app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();
