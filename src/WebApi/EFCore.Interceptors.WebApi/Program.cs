using EFCore.Interceptors.Infrastructure.Context;
using EFCore.Interceptors.Infrastructure.Extensions;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Configure Serilog
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .WriteTo.File("logs/efcore-interceptors-.txt", rollingInterval: RollingInterval.Day)
    .CreateLogger();

builder.Host.UseSerilog();

// Add services to the container.
builder.Services.AddControllers();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// Add MediatR for domain events
builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<Program>());

// Add HTTP context accessor for interceptors
builder.Services.AddHttpContextAccessor();

// Add infrastructure services with interceptors
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ??
                      "Server=(localdb)\\mssqllocaldb;Database=EFCoreInterceptorsDb;Trusted_Connection=true;MultipleActiveResultSets=true;";
builder.Services.AddPersistence(connectionString);

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

// Ensure database is created
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await context.Database.EnsureCreatedAsync();
}

app.Run();
