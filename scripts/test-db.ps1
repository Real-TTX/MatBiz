<#
  A throwaway PostgreSQL for the tests on another machine, never Docker Desktop on the development PC (the same as test-db.sh).

    $env:MATBIZ_TEST_SSH = '<ssh host>'; $env:MATBIZ_TEST_PORT = '<port>'
    ./scripts/test-db.ps1 up|env|down

    up    starts postgres:17 there (data in tmpfs, a random password), unless it runs already; waits until it answers
    env   prints MATBIZ_TEST_DB=Host=...;Port=...;Username=postgres;Password=...
          (set it: $env:MATBIZ_TEST_DB = (./scripts/test-db.ps1 env).Substring(15))
    down  removes the container and with it every database in it

  MATBIZ_TEST_SSH   the machine with Docker, as ssh knows it (a name from ~/.ssh/config, user@host ...); required
  MATBIZ_TEST_PORT  the port PostgreSQL gets there; default 15432
  MATBIZ_TEST_HOST  the address the tests connect to; default the host name ssh resolves MATBIZ_TEST_SSH to
  MATBIZ_TEST_NAME  the name of the container; default matbiz-test-pg (several runs and agents share it: each takes its own database)

  Nothing about the machine, its address or the password is kept in the repository: the password lives in the container only.
#>
param([Parameter(Mandatory = $true)][ValidateSet('up', 'env', 'down')][string]$Command)

$ErrorActionPreference = 'Stop'
$target = $env:MATBIZ_TEST_SSH
$port = if ($env:MATBIZ_TEST_PORT) { $env:MATBIZ_TEST_PORT } else { '15432' }
$name = if ($env:MATBIZ_TEST_NAME) { $env:MATBIZ_TEST_NAME } else { 'matbiz-test-pg' }

if (-not $target) {
    [Console]::Error.WriteLine('MATBIZ_TEST_SSH is not set: the machine (as ssh knows it) that runs the throwaway PostgreSQL.')
    exit 2
}

function Invoke-Remote([string]$command) {
    & ssh -T -o BatchMode=yes $target $command
}

function Get-TestHost {
    if ($env:MATBIZ_TEST_HOST) { return $env:MATBIZ_TEST_HOST }
    $line = & ssh -G $target 2>$null | Where-Object { $_ -like 'hostname *' } | Select-Object -First 1
    return $line.Substring('hostname '.Length)
}

switch ($Command) {
    'up' {
        if (Invoke-Remote "docker ps -q -f name=^$name`$") {
            [Console]::Error.WriteLine("$name runs already on $target.")
        }
        else {
            $bytes = New-Object byte[] 24
            [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
            $secret = -join ($bytes | ForEach-Object { '{0:x2}' -f $_ })
            Invoke-Remote "docker run -d --rm --name $name -p ${port}:5432 --tmpfs /var/lib/postgresql/data:rw -e POSTGRES_PASSWORD=$secret postgres:17" | Out-Null
            if ($LASTEXITCODE -ne 0) { exit 1 }
            [Console]::Error.WriteLine("$name started on $target, port $port.")
        }
        foreach ($i in 1..60) {
            Invoke-Remote "docker exec $name pg_isready -h 127.0.0.1 -U postgres -q" 2>$null
            if ($LASTEXITCODE -eq 0) {
                [Console]::Error.WriteLine("$name answers.")
                exit 0
            }
            Start-Sleep -Seconds 1
        }
        [Console]::Error.WriteLine("$name did not answer within a minute.")
        exit 1
    }
    'env' {
        $variables = Invoke-Remote "docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' $name" 2>$null
        $secret = $variables | Where-Object { $_ -like 'POSTGRES_PASSWORD=*' } | ForEach-Object { $_.Substring('POSTGRES_PASSWORD='.Length) } | Select-Object -First 1
        if (-not $secret) {
            [Console]::Error.WriteLine("$name does not run on ${target}: ./scripts/test-db.ps1 up")
            exit 1
        }
        $published = Invoke-Remote "docker port $name 5432/tcp" | Select-Object -First 1
        $actual = if ($published) { $published.Substring($published.LastIndexOf(':') + 1) } else { $port }
        "MATBIZ_TEST_DB=Host=$(Get-TestHost);Port=$actual;Username=postgres;Password=$secret"
    }
    'down' {
        Invoke-Remote "docker rm -f $name" 2>$null | Out-Null
        [Console]::Error.WriteLine("$name removed from $target.")
    }
}
