// Local development orchestration (needs Docker): a PostgreSQL container plus the ESS app,
// wired together with the same "EssDb" connection string name production uses.
// Run without the AppHost (dotnet run --project NexusEcom) to use the in-memory demo database instead.
var builder = DistributedApplication.CreateBuilder(args);

var essDb = builder.AddPostgres("postgres")
    .WithDataVolume("ess-postgres-dev")
    .AddDatabase("EssDb", databaseName: "ess");

builder.AddDotnetProject("nexusecom", "../NexusEcom/NexusEcom.csproj")
    .WithReference(essDb)
    .WaitFor(essDb);

builder.Build().Run();
