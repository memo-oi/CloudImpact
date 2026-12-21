using CloudImpact.Worker;
using Confluent.Kafka;
using Npgsql;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(
    builder.Configuration.GetConnectionString("CloudImpact")
    ?? "Host=localhost;Port=5432;Database=cloudimpact;Username=postgres"));
builder.Services.AddSingleton<IProducer<string, string>>(_ =>
    new ProducerBuilder<string, string>(new ProducerConfig
    {
        BootstrapServers = builder.Configuration["Kafka:BootstrapServers"] ?? "localhost:9092",
        EnableIdempotence = true,
        Acks = Acks.All,
        MessageTimeoutMs = 5000
    }).Build());
builder.Services.AddHostedService<OutboxRelay>();
await builder.Build().RunAsync();
