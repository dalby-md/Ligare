# Group cumulative asset downloads by the week the release was published.
# GitHub does not provide the date of each download in this response.
$ErrorActionPreference = 'Stop'
$cal = [Globalization.CultureInfo]::InvariantCulture.Calendar
$json = gh api --paginate --slurp repos/dalby-md/Ligare/releases
if ($LASTEXITCODE -ne 0) { throw 'Could not load Ligare releases from GitHub.' }

$pages = ConvertFrom-Json -InputObject ($json -join [Environment]::NewLine)
$releases = foreach ($page in $pages) { $page }
$releases |
  Where-Object { -not $_.draft -and $_.published_at } |
  ForEach-Object {
    $d = ([datetimeoffset]$_.published_at).UtcDateTime.Date
    $dow = if ($d.DayOfWeek -eq 0) { 7 } else { [int]$d.DayOfWeek }
    $mon = $d.AddDays(1 - $dow)
    $thu = $mon.AddDays(3)
    $wk = $cal.GetWeekOfYear($thu, [Globalization.CalendarWeekRule]::FirstFourDayWeek, [DayOfWeek]::Monday)
    $dl = [long]($_.assets | Measure-Object download_count -Sum).Sum
    [pscustomobject]@{
      Week = '{0}-W{1:D2}' -f $thu.Year, $wk
      Dates = '{0:yyyy-MM-dd}..{1:yyyy-MM-dd}' -f $mon, $mon.AddDays(6)
      Tag = $_.tag_name
      Downloads = $dl
    }
  } |
  Group-Object Week | Sort-Object Name -Descending |
  Select-Object @{N='ReleaseWeek';E={$_.Name}},
    @{N='Dates';E={$_.Group[0].Dates}},
    @{N='AssetDownloads';E={[long]($_.Group | Measure-Object Downloads -Sum).Sum}},
    @{N='Releases';E={($_.Group | ForEach-Object { "$($_.Tag) ($($_.Downloads))" }) -join ', '}} |
  Format-Table -AutoSize