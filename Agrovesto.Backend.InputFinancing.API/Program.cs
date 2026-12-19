using Agrovesto.Backend.API.Hosting;

const string migrationArgument = "--migrate-database";
string[] controllerTypeNames =
[
    "Agrovesto.Backend.API.Controllers.V2.Internal.InputFinancingController"
];

if (args.Contains(migrationArgument, StringComparer.OrdinalIgnoreCase))
{
    var applicationArgs = args
        .Where(argument => !string.Equals(
            argument,
            migrationArgument,
            StringComparison.OrdinalIgnoreCase))
        .ToArray();

    await NomaosMicroserviceHost.ApplyDatabaseMigrationsAsync(
        applicationArgs,
        "input-financing",
        controllerTypeNames);
    return;
}

var app = NomaosMicroserviceHost.Build(args, "input-financing", controllerTypeNames);
app.Run();
