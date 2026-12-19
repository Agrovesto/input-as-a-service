using Agrovesto.Backend.API.Hosting;

string[] controllerTypeNames =
[
    "Agrovesto.Backend.API.Controllers.V2.Internal.InputFinancingController"
];

if (NomaosMicroserviceHost.TryGetDatabaseMigrationArguments(args, out var applicationArgs))
{
    await NomaosMicroserviceHost.ApplyDatabaseMigrationsAsync(
        applicationArgs,
        "input-financing",
        controllerTypeNames);
    return;
}

var app = NomaosMicroserviceHost.Build(args, "input-financing", controllerTypeNames);
app.Run();
