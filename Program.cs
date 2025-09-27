using SqlServerbackupservice;

var builder = Host.CreateApplicationBuilder(args);

// 👇 Configure logging
builder.Logging.ClearProviders(); // Remove all default logging providers (Console, Debug, etc.)

// Add only what you want back (e.g., Console)
builder.Logging.AddConsole();

// Configure logging levels
builder.Logging.AddFilter("Microsoft", LogLevel.Warning); // Suppress most Microsoft logs
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.None); // Suppress startup logs
builder.Logging.AddFilter("System", LogLevel.Warning); // Optional: hide system logs
builder.Logging.AddFilter("SqlServerbackupservice", LogLevel.Information); // Your namespace logs

// Register Worker
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
