# Unit tests and coverage

Run the solution tests with:

```bash
dotnet test Nomaos.InputFinancing.sln --configuration Release
```

Collect line coverage in both Cobertura and OpenCover formats with:

```bash
dotnet test Nomaos.InputFinancing.sln \
  --configuration Release \
  --collect:"XPlat Code Coverage" \
  --settings tests/coverage.runsettings \
  --results-directory TestResults
```

The coverage files are written beneath `TestResults/`. EF Core migration source files are excluded so generated schema history does not distort application-code coverage. This enables local coverage collection; no minimum coverage threshold or CI publishing gate is set here.
