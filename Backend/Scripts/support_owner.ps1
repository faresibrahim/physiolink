<#
    PhysioLink support: create a clinic's owner profile, or reset an owner's
    forgotten password. Calls the API's support endpoints.
    See docs/profiles-rbac/DEPLOY.md.

    The temporary password is generated here and shown once. Give it to the owner by
    phone, after checking who they are. They must replace it when they first sign in.

    The support key is read from $env:PHYSIOLINK_SUPPORT_KEY, or asked for. Don't pass
    it on the command line: PowerShell saves commands to a history file.

    Usage (from the repo root):
        powershell -ExecutionPolicy Bypass -File Backend/Scripts/support_owner.ps1 list
        ... create -ClinicId <id> -Name "<owner's name>"
        ... reset -ProfileId <id>
        ... list -ApiUrl http://localhost:5218     # a local API
#>
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet('list', 'create', 'reset')]
    [string]$Action,

    [guid]$ClinicId,
    [string]$Name,
    [guid]$ProfileId,
    [string]$ApiUrl = 'https://physiolink-production.up.railway.app'
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

# The key must not travel unencrypted, except to this computer.
$uri = [Uri]$ApiUrl
if ($uri.Scheme -ne 'https' -and -not $uri.IsLoopback) { throw 'ApiUrl must start with https://' }

if ($Action -eq 'create' -and (-not $PSBoundParameters.ContainsKey('ClinicId') -or [string]::IsNullOrWhiteSpace($Name))) {
    throw 'create needs -ClinicId and -Name. Use list to find the clinic.'
}
if ($Action -eq 'reset' -and -not $PSBoundParameters.ContainsKey('ProfileId')) {
    throw 'reset needs -ProfileId. Use list to find the owner.'
}

$key = $env:PHYSIOLINK_SUPPORT_KEY
if (-not $key) {
    $secure = Read-Host 'Support key' -AsSecureString
    $key = (New-Object Net.NetworkCredential('', $secure)).Password
}

function New-TemporaryPassword {
    # No 0/O, 1/l/I: it is read out over the phone. About 69 bits.
    $letters = 'abcdefghjkmnpqrstuvwxyz23456789'
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    $byte = New-Object byte[] 1
    $chars = New-Object Collections.Generic.List[char]
    while ($chars.Count -lt 14) {
        $random.GetBytes($byte)
        # Skip the top of the range so every character is equally likely.
        if ($byte[0] -lt 248) { $chars.Add($letters[$byte[0] % $letters.Length]) }
    }
    $random.Dispose()
    $text = -join $chars
    return $text.Substring(0, 5) + '-' + $text.Substring(5, 5) + '-' + $text.Substring(10, 4)
}

function Invoke-Support([string]$Method, [string]$Path, $Body) {
    $request = @{
        Method          = $Method
        Uri             = $ApiUrl.TrimEnd('/') + '/api/internal/support/' + $Path
        Headers         = @{ 'X-PhysioLink-Support-Key' = $key }
        UseBasicParsing = $true
    }
    if ($Body) {
        # Bytes, so an Arabic name arrives intact from Windows PowerShell.
        $request.Body = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json))
        $request.ContentType = 'application/json; charset=utf-8'
    }
    try {
        $response = Invoke-WebRequest @request
        $text = [Text.Encoding]::UTF8.GetString($response.RawContentStream.ToArray())
        return ($text | ConvertFrom-Json)
    }
    catch {
        $status = 0
        if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode }
        switch ($status) {
            400 { throw 'Refused: check the name (required, at most 201 characters).' }
            401 { throw 'Refused: the support key is wrong.' }
            404 { throw 'Not found: the id is wrong, or PHYSIOLINK_SUPPORT_KEY is not set on the API.' }
            409 { throw 'Refused: that clinic already has an active owner with this name, or this owner is inactive.' }
            429 { throw 'Too many calls. Wait a minute and try again.' }
            default { throw "The call failed (status $status): $($_.Exception.Message)" }
        }
    }
}

function Show-Owner($Owner, [string]$Password) {
    Write-Output "Owner:              $($Owner.displayName)"
    Write-Output "Profile id:         $($Owner.profileId)"
    Write-Output "Temporary password: $Password"
    Write-Output 'Give it to the owner by phone. It is not shown again.'
}

switch ($Action) {
    'list' {
        foreach ($clinic in (Invoke-Support 'GET' 'clinics')) {
            $note = ''
            if (-not $clinic.isActive) { $note = '  (inactive)' }
            Write-Output "$($clinic.name)$note"
            Write-Output "  clinic id:  $($clinic.clinicId)"
            if (-not $clinic.owners) { Write-Output '  no owner yet' }
            foreach ($owner in $clinic.owners) {
                $state = @()
                if (-not $owner.isActive) { $state += 'inactive' }
                if ($owner.isLocked) { $state += 'locked' }
                if ($owner.mustChangePassword) { $state += 'temporary password' }
                $suffix = ''
                if ($state) { $suffix = '  (' + ($state -join ', ') + ')' }
                Write-Output "  owner:      $($owner.displayName)$suffix"
                Write-Output "  profile id: $($owner.profileId)"
            }
            Write-Output ''
        }
    }
    'create' {
        $password = New-TemporaryPassword
        $owner = Invoke-Support 'POST' "clinics/$ClinicId/owners" @{ displayName = $Name; temporaryPassword = $password }
        Show-Owner $owner $password
    }
    'reset' {
        $password = New-TemporaryPassword
        $owner = Invoke-Support 'POST' "owners/$ProfileId/reset-password" @{ temporaryPassword = $password }
        Show-Owner $owner $password
    }
}
