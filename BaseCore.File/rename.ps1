# 设置控制台编码为 UTF-8（避免中文乱码）
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8
chcp 65001 > $null

# 定位到脚本所在目录（确保相对路径正确）
Set-Location $PSScriptRoot

# 1. 定义替换的字符串
$oldString = "FTAppApi.DDD"
$newString = "BaseCore.File"

Write-Host "中文测试" -ForegroundColor Cyan

# 2. 定义需要处理的项（原路径和目标路径）
$editItems = [System.Collections.Generic.List[PSObject]]::new()
$editItems.Add([PSCustomObject]@{ 
    BasePath     = ".\FTAppApi.DDD.Application"
    CSFilePath   = ".\FTAppApi.DDD.Application\FTAppApi.DDD.Application.csproj"
})
$editItems.Add([PSCustomObject]@{ 
    BasePath     = ".\FTAppApi.DDD.Domain"
    CSFilePath   = ".\FTAppApi.DDD.Domain\FTAppApi.DDD.Domain.csproj"
})
$editItems.Add([PSCustomObject]@{ 
    BasePath     = ".\FTAppApi.DDD.Model"
    CSFilePath   = ".\FTAppApi.DDD.Model\FTAppApi.DDD.Model.csproj"
})
$editItems.Add([PSCustomObject]@{ 
    BasePath     = ".\FTAppApi.DDD.ViewModel"
    CSFilePath   = ".\FTAppApi.DDD.ViewModel\FTAppApi.DDD.ViewModel.csproj"
})

# 3. 遍历处理每个项目
foreach ($item in $editItems) {
    Write-Host "`n处理项目: $($item.BasePath)" -ForegroundColor Yellow

    # ========== 检查文件是否存在 ==========
    if (-not (Test-Path -Path $item.CSFilePath -PathType Leaf)) {
        Write-Host "  跳过：文件不存在 -> $($item.CSFilePath)" -ForegroundColor Red
        continue
    }

    # ========== 步骤1：修改文件内容 ==========
    try {
        $content = Get-Content -Path $item.CSFilePath -Raw -Encoding UTF8
        $newContent = $content -replace $oldString, $newString
        $newContent | Set-Content -Path $item.CSFilePath -Encoding UTF8 -NoNewline
        Write-Host "  已更新文件内容: $($item.CSFilePath)" -ForegroundColor Green
    }
    catch {
        Write-Host "  文件内容修改失败: $_" -ForegroundColor Red
        continue
    }

    # ========== 步骤2：重命名文件 ==========
    $newCSFilePath = $item.CSFilePath -replace $oldString, $newString
    $newFileName = Split-Path $newCSFilePath -Leaf   # 仅文件名（含扩展名）
    try {
        Rename-Item -Path $item.CSFilePath -NewName $newFileName -ErrorAction Stop
        Write-Host "  文件重命名成功: $newFileName" -ForegroundColor Green
        # 更新当前项的文件路径为新的路径（供后续可能的引用）
        $item.CSFilePath = Join-Path (Split-Path $item.CSFilePath -Parent) $newFileName
    }
    catch {
        Write-Host "  文件重命名失败: $_" -ForegroundColor Red
        # 文件重命名失败则不再继续处理该项目的文件夹重命名
        continue
    }

    # ========== 步骤3：重命名文件夹 ==========
    # 检查原文件夹是否存在
    if (-not (Test-Path -Path $item.BasePath -PathType Container)) {
        Write-Host "  跳过文件夹重命名：原文件夹不存在 -> $($item.BasePath)" -ForegroundColor Red
        continue
    }

    $newBasePathFull = $item.BasePath -replace $oldString, $newString
    $newFolderName = Split-Path $newBasePathFull -Leaf   # 仅文件夹名
    # 检查目标文件夹是否已存在（避免冲突）
    $parentDir = Split-Path $item.BasePath -Parent
    $targetFolder = Join-Path $parentDir $newFolderName
    if (Test-Path -Path $targetFolder -PathType Container) {
        Write-Host "  跳过文件夹重命名：目标文件夹已存在 -> $targetFolder" -ForegroundColor Red
        continue
    }

    try {
        Rename-Item -Path $item.BasePath -NewName $newFolderName -ErrorAction Stop
        Write-Host "  文件夹重命名成功: $newFolderName" -ForegroundColor Green
    }
    catch {
        Write-Host "  文件夹重命名失败: $_" -ForegroundColor Red
    }
}

Write-Host "`n替换完成！已将 '$oldString' 替换为 '$newString'" -ForegroundColor Cyan
pause