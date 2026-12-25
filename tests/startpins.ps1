# Turns the pinned list of the Windows Start menu into app ids, in the same order. Writes them to $Out as JSON.
param([string]$Out)
$t="$env:TEMP\startpins.json"; Export-StartLayout -Path $t; $j=Get-Content $t -Raw -Encoding UTF8 | ConvertFrom-Json; Remove-Item $t
$sh=New-Object -ComObject Shell.Application; $byId=@{}; $byName=@{}
foreach($i in $sh.NameSpace('shell:AppsFolder').Items()){ $byId[$i.Path]=$i; if(!$byName[$i.Name]){ $byName[$i.Name]=$i.Path } }
$ids=@(); foreach($p in $j.pinnedList){
  $id=$null; $label=$p.packagedAppId
  if($p.packagedAppId){ if($byId[$p.packagedAppId]){ $id=$byId[$p.packagedAppId].Path } }
  else { $f=[Environment]::ExpandEnvironmentVariables($p.desktopAppLink); $label=[IO.Path]::GetFileNameWithoutExtension($f)
    if(Test-Path -LiteralPath $f){ $it=$sh.NameSpace((Split-Path $f)).ParseName((Split-Path $f -Leaf)); $a=$it.ExtendedProperty('System.AppUserModel.ID'); if($a -and $byId[$a]){ $id=$byId[$a].Path } }
    if(!$id -and $byName[$label]){ $id=$byName[$label]; $label+=' (by name)' } elseif(!$id){ $label+=" (link exists: $(Test-Path -LiteralPath $f))" } }
  if($id){ $ids+=$id } ; "$(if($id){'ok  '}else{'MISS'}) $label" }
[IO.File]::WriteAllText($Out,(ConvertTo-Json @($ids)),(New-Object Text.UTF8Encoding $false)); "$($ids.Count) of $($j.pinnedList.Count)"
