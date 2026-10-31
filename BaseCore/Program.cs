using Microsoft.AspNetCore.Authentication.JwtBearer;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);

// Add service defaults & Aspire client integrations.
builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddProblemDetails();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.AddCustomInit();

var app = builder.Build().UseDefaultServiceProvider();  // Furion 4.9.4.9+ 支持

// Configure the HTTP request pipeline.
//app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.AddCustomInit();

app.MapGet("/", () => "首页");

app.MapDefaultEndpoints();

app.Run();
