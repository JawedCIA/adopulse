using AdoPulse.MockAdo;

var builder = WebApplication.CreateBuilder(args);
MockHost.ConfigureServices(builder);

var app = builder.Build();
MockHost.ConfigurePipeline(app);

app.Run();

/// <summary>Entry point, public so integration tests can host the mock with WebApplicationFactory.</summary>
public partial class Program;
