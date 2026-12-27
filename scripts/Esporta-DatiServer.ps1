<#
  Esporta i dati di ContiInTasca (SQL Server) in un file .json da aprire con ContiInTasca Portable.
  Legge soltanto: non modifica il database.

  Esempi (Windows PowerShell):
    .\Esporta-DatiServer.ps1
        database di produzione sul PC di casa (Docker, localhost,1433): chiede la password di sa
    .\Esporta-DatiServer.ps1 -Server "MARILENA\JSQLDEV" -AutenticazioneWindows
        database di sviluppo

  ATTENZIONE: il file .json NON è cifrato. Copialo sul telefono via cavo, importalo e poi cancellalo
  da PC e telefono (anche dal Cestino). Non mandarlo per email o WhatsApp.
#>
[CmdletBinding()]
param(
    [string]$Server = "localhost,1433",
    [string]$Database = "ContiInTasca",
    [string]$Utente = "sa",
    [switch]$AutenticazioneWindows,
    [string]$File = (Join-Path $env:LOCALAPPDATA "ContiInTasca\ContiInTasca-dati.json")
)
$ErrorActionPreference = "Stop"

# Il file è in chiaro: mai in una cartella copiata sul cloud.
$File = [System.IO.Path]::GetFullPath($File)
foreach ($nuvola in @($env:OneDrive, $env:OneDriveConsumer, $env:OneDriveCommercial) | Where-Object { $_ }) {
    if ($File.StartsWith($nuvola, [StringComparison]::OrdinalIgnoreCase)) {
        throw "La cartella scelta è sincronizzata con OneDrive. Usa -File con un percorso locale."
    }
}
[void](New-Item -ItemType Directory -Force -Path (Split-Path $File))

$b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
$b["Data Source"] = $Server
$b["Initial Catalog"] = $Database
$b["TrustServerCertificate"] = $true
$b["Application Name"] = "Esporta-DatiServer"
if ($AutenticazioneWindows) {
    $b["Integrated Security"] = $true
    $cn = New-Object System.Data.SqlClient.SqlConnection $b.ConnectionString
} else {
    $segreta = Read-Host "Password di $Utente" -AsSecureString
    $segreta.MakeReadOnly()
    $cn = New-Object System.Data.SqlClient.SqlConnection $b.ConnectionString
    $cn.Credential = New-Object System.Data.SqlClient.SqlCredential($Utente, $segreta)
}

$tabelle = [ordered]@{
    Movimenti      = "SELECT MovimentoID, Movimento, DataMovimento, DataContabile, Importo, TipoMovimentoID, GirocontoID, CategoriaID, ContoID, Note, Descrizione, SystemDate FROM dbo.CntMovimenti"
    Conti          = "SELECT ContoID, ContoTipologiaID, Conto, DataInizio, DataFine, BancaID, IBAN, SwiftBic, Valuta, SystemDate FROM dbo.CntConti"
    Categorie      = "SELECT CategoriaID, Categoria, DataInizio, DataFine, CategoriaPadreID, SystemDate FROM dbo.CntCategorie"
    Alias          = "SELECT CategoriaAliasID, CategoriaID, Alias, SystemDate FROM dbo.CntCategorieAlias"
    Tag            = "SELECT TagID, Tag, Colore, Visibilita, UtenteID, SystemDate FROM dbo.CntTag"
    MovimentiTag   = "SELECT MovimentoID, TagID, SystemDate FROM dbo.CntMovimentiTag"
    Regole         = "SELECT RegolaID, Descrizione, ContoPartenzaID, ContoArrivoID, IbanArrivo, Direzione, NoteLike, CategoriaID, Priorita, Attivo, SystemDate FROM dbo.CntRegoleCategorizzazione"
    RegoleTag      = "SELECT RegolaID, TagID, SystemDate FROM dbo.CntRegoleCategorizzazioneTag"
    Ricorrenti     = "SELECT SpesaRicorrenteID, Descrizione, ContoID, CategoriaID, ParolaChiave, ImportoPrevisto, Frequenza, GiornoMese, DataInizio, DataFine, Stato, UtenteID, SystemDate FROM dbo.CntSpeseRicorrenti"
    Saldi          = "SELECT ContoSaldoStoricoID, ContoID, DataSaldo, SaldoContabile, SaldoDisponibile, Origine, SystemDate FROM dbo.CntContiSaldiStorico"
    TipologieConti = "SELECT ContoTipologiaID, ContoTipologia, IsContoBancario, DataInizio, DataFine, ContoBancarioTipologiaID, SystemDate FROM dbo.CntContiTipologie"
    Banche         = "SELECT BancaID, Banca, SystemDate FROM dbo.CntBanche"
    Persone        = "SELECT PersonaID, Nome, Cognome FROM dbo.AnaPersone WHERE Nome IS NOT NULL AND Cognome IS NOT NULL"
}

$cn.Open()
try {
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('{"Formato":"ContiInTasca-Server-1"')
    foreach ($t in $tabelle.Keys) {
        $cmd = $cn.CreateCommand()
        $cmd.CommandTimeout = 300
        $cmd.CommandText = $tabelle[$t] + " FOR JSON PATH"
        # FOR JSON spezza il testo in più righe: vanno unite.
        $j = New-Object System.Text.StringBuilder
        $rd = $cmd.ExecuteReader()
        while ($rd.Read()) { [void]$j.Append($rd.GetString(0)) }
        $rd.Close()
        if ($j.Length -eq 0) { [void]$j.Append("[]") }
        [void]$sb.Append(',"').Append($t).Append('":').Append($j.ToString())

        $cmd.CommandText = "SELECT COUNT(*) FROM (" + $tabelle[$t] + ") x"
        Write-Host ("{0,-15} {1,7}" -f $t, $cmd.ExecuteScalar())
    }
    [void]$sb.Append('}')
    [System.IO.File]::WriteAllText($File, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
}
finally { $cn.Close() }

Write-Host ""
Write-Host "Creato: $File" -ForegroundColor Green
Start-Process explorer.exe "/select,`"$File`""
Write-Host "Non è cifrato: dopo l'importazione cancellalo da PC e telefono." -ForegroundColor Yellow
