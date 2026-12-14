# Test window for Customizer 2.0: classic controls, a greyed-out button and custom-painted text.
# Run:  powershell -ExecutionPolicy Bypass -File tests\TestTarget.ps1
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace Native -Name Dpi -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
[Native.Dpi]::SetProcessDPIAware() | Out-Null
[System.Windows.Forms.Application]::EnableVisualStyles()

$f = New-Object System.Windows.Forms.Form
$f.Text = "Customizer Test Target"
$f.Size = New-Object System.Drawing.Size 520, 360
$f.StartPosition = "Manual"
$f.Location = New-Object System.Drawing.Point 200, 200

$yes = New-Object System.Windows.Forms.Button -Property @{ Text = "Evet"; FlatStyle = "System"; Location = "20,20"; Size = "120,34" }
$no  = New-Object System.Windows.Forms.Button -Property @{ Text = "Hayır"; FlatStyle = "System"; Location = "160,20"; Size = "120,34"; Enabled = $false }
$label = New-Object System.Windows.Forms.Label -Property @{ Text = "Classic label text"; FlatStyle = "System"; Location = "20,80"; AutoSize = $true }
$label.Font = New-Object System.Drawing.Font "Segoe UI", 11
$panel = New-Object System.Windows.Forms.Panel -Property @{ Location = "20,130"; Size = "460,160" }
$panel.BackColor = [System.Drawing.Color]::FromArgb(30, 41, 59)
$panel.Add_Paint({
    param($s, $e)
    $big = New-Object System.Drawing.Font "Segoe UI", 16
    $small = New-Object System.Drawing.Font "Segoe UI", 11
    [System.Windows.Forms.TextRenderer]::DrawText($e.Graphics, "Painted Hello World", $big, (New-Object System.Drawing.Point 16, 20), [System.Drawing.Color]::White)
    [System.Windows.Forms.TextRenderer]::DrawText($e.Graphics, "Status: Ready to install", $small, (New-Object System.Drawing.Point 16, 80), [System.Drawing.Color]::FromArgb(250, 204, 21))
})
$yes.Add_Click({ [System.Windows.Forms.MessageBox]::Show("Evet clicked") | Out-Null })
$f.Controls.AddRange(@($yes, $no, $label, $panel))
[System.Windows.Forms.Application]::Run($f)
