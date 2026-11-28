using BankSphere.EventBus;
using BankSphere.Observability;
using BankSphere.Persistence;
using BankSphere.ServiceDefaults;
using BankSphere.TransactionMonitoring.Worker;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
var sql = builder.Configuration.GetConnectionString("Banking")
    ?? throw new InvalidOperationException("Configure ConnectionStrings:Banking for monitoring.");
var broker = builder.Configuration.GetConnectionString("rabbitmq")
    ?? throw new InvalidOperationException("Configure ConnectionStrings:rabbitmq for monitoring.");
var redis = builder.Configuration.GetConnectionString("redis")
    ?? throw new InvalidOperationException("Configure ConnectionStrings:redis for monitoring.");
builder.Services.AddDbContext<MonitoringDbContext>(options => MonitoringDbContext.Configure(options, sql));
builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redis);
builder.Services.AddScoped<MonitoringRules>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSqlReadinessCheck<MonitoringDbContext>();
builder.Services.AddHealthChecks().AddCheck<RedisReadinessCheck>("redis", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
builder.Services.AddRabbitEventBus(broker)
    .AddRabbitConsumer<MonitorTransactions>(BankingEvents.TransactionCreated)
    .AddOutboxDispatcher<MonitoringDbContext>(BankingEvents.SuspiciousTransactionDetected);

var app = builder.Build();
await app.InitializeDatabaseAsync<MonitoringDbContext>();
app.MapBankSphereHealthChecks();
await app.RunAsync();
