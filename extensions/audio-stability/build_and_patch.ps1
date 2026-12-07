param([Parameter(Mandatory=$true)][string]$RuntimeDirectory,[Parameter(Mandatory=$true)][string]$CecilPath)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot;$runtime=(Resolve-Path -LiteralPath $RuntimeDirectory).Path
$compiler='C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:library /optimize+ "/out:$runtime\lib\Captura.AudioStability.dll" "/r:$runtime\lib\Captura.Base.dll" "$root\AudioDispatch.cs"
if($LASTEXITCODE -ne 0){throw 'Audio stability helper compilation failed'}
Add-Type -Path $CecilPath
function Expand-Branches($method){foreach($i in $method.Body.Instructions){if($i.OpCode.OperandType -eq [Mono.Cecil.Cil.OperandType]::ShortInlineBrTarget){$i.OpCode=[Mono.Cecil.Cil.OpCodes].GetField(($i.OpCode.Code.ToString() -replace '_S$','')).GetValue($null)}}}
$helper=[Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $runtime 'lib\Captura.AudioStability.dll'))
try{
 $api=$helper.MainModule.Types|Where-Object FullName -eq 'CapturaAudioStability.AudioDispatch'
 foreach($file in @('Captura.Bass.dll','Captura.FFmpeg.dll','Screna.dll')){
  $path=Join-Path $runtime ('lib\'+$file);$asm=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($path)
  try{
   function Import-Api($name){$asm.MainModule.ImportReference(($api.Methods|Where-Object Name -eq $name))}
   if($file -eq 'Captura.Bass.dll'){
    foreach($kind in @('MixedAudioProvider','BassAudioProvider')){
     $type=$asm.MainModule.Types|Where-Object FullName -eq ('Captura.Models.'+$kind)
     $method=$type.Methods|Where-Object Name -eq $(if($kind -eq 'MixedAudioProvider'){'Procedure'}else{'RecordProcedure'})
     $field=$type.Fields|Where-Object Name -eq 'DataAvailable'
     if(!$method -or !$field){throw 'Audio callback layout changed'}
     $method.Body.ExceptionHandlers.Clear();$method.Body.Variables.Clear();$method.Body.Instructions.Clear();$method.Body.InitLocals=$false;$il=$method.Body.GetILProcessor()
     $il.Append($il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0));$il.Append($il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0));$il.Append($il.Create([Mono.Cecil.Cil.OpCodes]::Ldfld,$field))
     $pointer=if($kind -eq 'MixedAudioProvider'){$method.Parameters[2]}else{$method.Parameters[1]}
     $length=if($kind -eq 'MixedAudioProvider'){$method.Parameters[3]}else{$method.Parameters[2]}
     $il.Append($il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg,$pointer));$il.Append($il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg,$length));$il.Append($il.Create([Mono.Cecil.Cil.OpCodes]::Call,(Import-Api 'Capture')))
     if($kind -eq 'MixedAudioProvider'){$il.Append($il.Create([Mono.Cecil.Cil.OpCodes]::Pop))};$il.Append($il.Create([Mono.Cecil.Cil.OpCodes]::Ret))
     $dispose=$type.Methods|Where-Object {$_.Name -eq 'Dispose' -and $_.Parameters.Count -eq 0}
     if(!@($dispose.Body.Instructions|Where-Object {$_.OpCode.Code -eq [Mono.Cecil.Cil.Code]::Call -and $_.Operand.ToString() -match 'AudioDispatch::Complete'}).Count){$proc=$dispose.Body.GetILProcessor();$first=$dispose.Body.Instructions[0];$proc.InsertBefore($first,$proc.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0));$proc.InsertBefore($first,$proc.Create([Mono.Cecil.Cil.OpCodes]::Call,(Import-Api 'Complete')))}
     Expand-Branches $dispose
    }
   }elseif($file -eq 'Captura.FFmpeg.dll'){
    $writer=$asm.MainModule.Types|Where-Object FullName -eq 'Captura.Models.FFmpegWriter'
    $method=$writer.Methods|Where-Object Name -eq 'WriteAudio'
    $calls=@($method.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'WriteAsync'})
    if($calls.Count -gt 1){throw 'Unexpected audio pipe writer'}
    foreach($call in $calls){$call.OpCode=[Mono.Cecil.Cil.OpCodes]::Call;$call.Operand=Import-Api 'WriteThenComplete'}
    if($calls.Count -eq 0 -and !@($method.Body.Instructions|Where-Object {$_.Operand -and $_.Operand.ToString() -match 'AudioDispatch::WriteThenComplete'}).Count){throw 'Audio pipe write hook missing'}
    Expand-Branches $method
   }else{
    $recorder=$asm.MainModule.Types|Where-Object FullName -eq 'Screna.Recorder'
    $audio=$recorder.Fields|Where-Object Name -eq '_audioProvider';$gate=$recorder.Fields|Where-Object Name -eq '_continueCapturing'
    $dispose=$recorder.Methods|Where-Object {$_.Name -eq 'Dispose' -and $_.Parameters.Count -eq 0}
    if(!@($dispose.Body.Instructions|Where-Object {$_.OpCode.Code -eq [Mono.Cecil.Cil.Code]::Call -and $_.Operand.ToString() -match 'AudioDispatch::BeforeDispose'}).Count){
     $il=$dispose.Body.GetILProcessor();$first=$dispose.Body.Instructions[0]
     $il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0));$il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldfld,$audio));$il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0));$il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldfld,$gate));$il.InsertBefore($first,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,(Import-Api 'BeforeDispose')))
    }
    $stop=$recorder.Methods|Where-Object {$_.Name -eq 'Stop' -and $_.Parameters.Count -eq 0}
    if(!@($stop.Body.Instructions|Where-Object {$_.OpCode.Code -eq [Mono.Cecil.Cil.Code]::Call -and $_.Operand.ToString() -match 'AudioDispatch::Flush'}).Count){$il=$stop.Body.GetILProcessor();foreach($ret in @($stop.Body.Instructions|Where-Object {$_.OpCode.Code -eq [Mono.Cecil.Cil.Code]::Ret})){$start=$il.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0);foreach($branch in $stop.Body.Instructions){if($branch.Operand -is [Mono.Cecil.Cil.Instruction] -and $branch.Operand -eq $ret){$branch.Operand=$start}};$il.InsertBefore($ret,$start);$il.InsertBefore($ret,$il.Create([Mono.Cecil.Cil.OpCodes]::Ldfld,$audio));$il.InsertBefore($ret,$il.Create([Mono.Cecil.Cil.OpCodes]::Call,(Import-Api 'Flush')))}}
    $handler=$recorder.Methods|Where-Object Name -eq 'AudioProvider_DataAvailable'
    $imageCheck=@($handler.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq '_imageProvider'})
    foreach($check in $imageCheck){if($check.Previous.OpCode.Code -ne [Mono.Cecil.Cil.Code]::Ldarg_0 -or $check.Next.OpCode.Code -notin @([Mono.Cecil.Cil.Code]::Brtrue,[Mono.Cecil.Cil.Code]::Brtrue_S)){throw 'Recorder error handling differs from inspected version'};$check.Previous.OpCode=[Mono.Cecil.Cil.OpCodes]::Nop;$check.OpCode=[Mono.Cecil.Cil.OpCodes]::Nop;$check.Operand=$null;$check.Next.OpCode=[Mono.Cecil.Cil.OpCodes]::Nop;$check.Next.Operand=$null}
    foreach($method in @($dispose,$stop,$handler)){Expand-Branches $method}
   }
   $asm.Write($path+'.audio-pending')
  }finally{$asm.Dispose()}
  [IO.File]::Move($path+'.audio-pending',$path,$true)
 }
}finally{$helper.Dispose()}
'PASS: owned FIFO audio packets, worker-completed writes, pause/stop draining and audio error reporting patched.'
