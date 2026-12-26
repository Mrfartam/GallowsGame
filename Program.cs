using System.Security.Claims;
using System.Text;
using Confluent.Kafka;
using GallowsGame.DBInfrastructure;
using GallowsGame.Infrastructure;
using GallowsGame.Middleware;
using GallowsGame.Models;
using GallowsGame.Services;
using GallowsGame.Services.Interfaces;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

ReadSecretFile(builder.Configuration, "JwtSettings:SecretFile", "JwtSettings:Secret");
ReadSecretFile(builder.Configuration, "Admin:PasswordFile", "Admin:Password");

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection не настроена.");
ReadDatabasePassword(builder.Configuration, ref connectionString);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddAuthorization();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IGallowsGameService, GallowsGameService>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddDbContext<GallowsGameDBContext>(options => options.UseNpgsql(connectionString));

var kafkaBootstrapServers = builder.Configuration["Kafka:BootstrapServers"] ?? "localhost:9092";
builder.Services.AddSingleton<IProducer<string, string>>(_ =>
{
    var producerConfig = new ProducerConfig
    {
        BootstrapServers = kafkaBootstrapServers,
        Acks = Acks.All,
        EnableIdempotence = true,
        MessageSendMaxRetries = 10,
        RetryBackoffMs = 500
    };
    return new ProducerBuilder<string, string>(producerConfig).Build();
});
builder.Services.AddHostedService<OutboxPublisherWorker>();

var jwtSettings = builder.Configuration.GetSection("JwtSettings");
var jwtSecret = jwtSettings["Secret"];
if (string.IsNullOrWhiteSpace(jwtSecret) || Encoding.UTF8.GetByteCount(jwtSecret) < 32)
    throw new InvalidOperationException("JwtSettings:Secret должен содержать не менее 32 байт.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            ValidateIssuer = true,
            ValidIssuer = jwtSettings["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwtSettings["Audience"],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role
        };
    });

var app = builder.Build();
app.UseMiddleware<ApiExceptionMiddleware>();

// The container serves HTTP internally. TLS should terminate at the VPS reverse proxy.
app.UseDefaultFiles();
app.UseStaticFiles();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.UseAuthentication();
app.UseMiddleware<RefreshUserClaimsMiddleware>();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/room/{roomId:guid}", (Guid roomId) => Results.Redirect($"/?roomId={roomId:D}"));
app.MapGet("/health", () => Results.Ok(new { Status = "Alive", Utc = DateTime.UtcNow }));

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GallowsGameDBContext>();
    var bootstrapLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
        .CreateLogger("AdminBootstrap");
    await db.Database.MigrateAsync();
    await SeedAdminAsync(db, builder.Configuration, bootstrapLogger);
}

app.Run();

static void ReadSecretFile(IConfiguration configuration, string fileKey, string valueKey)
{
    var path = configuration[fileKey];
    if (!string.IsNullOrWhiteSpace(path))
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Файл секрета для {valueKey} не найден.", path);
        configuration[valueKey] = File.ReadAllText(path).Trim();
    }
}

static void ReadDatabasePassword(IConfiguration configuration, ref string connectionString)
{
    var path = configuration["Database:PasswordFile"];
    if (string.IsNullOrWhiteSpace(path))
        return;

    if (!File.Exists(path))
        throw new FileNotFoundException("Файл пароля PostgreSQL не найден.", path);

    var connectionBuilder = new NpgsqlConnectionStringBuilder(connectionString)
    {
        Password = File.ReadAllText(path).Trim()
    };
    connectionString = connectionBuilder.ConnectionString;
}

static async Task SeedAdminAsync(GallowsGameDBContext db, IConfiguration configuration, ILogger logger)
{
    var login = configuration["Admin:Login"];
    var password = configuration["Admin:Password"];
    if (string.IsNullOrWhiteSpace(login) && string.IsNullOrWhiteSpace(password))
        return;
    if (string.IsNullOrWhiteSpace(login) || string.IsNullOrEmpty(password))
        throw new InvalidOperationException("Для начального администратора нужно задать Admin:Login и Admin:Password.");

    var normalizedName = UsernameRules.NormalizeAndValidate(login);
    if (password.Length < 8 || Encoding.UTF8.GetByteCount(password) > 72)
        throw new InvalidOperationException("Пароль начального администратора должен содержать минимум 8 символов и не более 72 байт UTF-8.");

    var existing = await db.Users.FirstOrDefaultAsync(u => u.NormalizedName == normalizedName);
    if (existing is not null)
    {
        if (existing.Role != "Admin")
            logger.LogWarning("Начальный ADMIN_LOGIN уже занят аккаунтом без роли Admin. Аккаунт не изменён; используйте другой ADMIN_LOGIN или назначьте роль через существующего администратора.");
        return;
    }

    db.Users.Add(new User
    {
        Name = login,
        NormalizedName = normalizedName,
        PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
        Role = "Admin",
        IsBanned = false,
        DayOfStreak = 0,
        LastEntry = DateTime.UtcNow
    });
    await db.SaveChangesAsync();
}
