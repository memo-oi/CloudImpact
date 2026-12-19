# Start the API against the local PostgreSQL instance used in B02.
$ErrorActionPreference = 'Stop'
$previousPassword = $env:PGPASSWORD
$password = Read-Host 'PostgreSQL password for postgres@localhost:5432/cloudimpact' -AsSecureString
try {
    $env:PGPASSWORD = [System.Net.NetworkCredential]::new('', $password).Password
    dotnet run --project "$PSScriptRoot/src/CloudImpact.Api" --launch-profile http
}
finally {
    $env:PGPASSWORD = $previousPassword
    $password.Dispose()
}
