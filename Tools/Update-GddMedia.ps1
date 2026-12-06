param([string]$CaptureDirectory='Artifacts/FeedbackValidation')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.Drawing
$root=Split-Path $PSScriptRoot -Parent
$document=Join-Path $root 'Assets/ArchiveNull/Documentation/GDD_Archive_NULL-V12.docx'
$pending=Join-Path $root '.utmp/GDD-with-gameplay-media.docx'
Copy-Item -LiteralPath $document -Destination $pending -Force
function Read-ZipText($zip,$name) {
    $reader=[IO.StreamReader]::new($zip.GetEntry($name).Open())
    try {$reader.ReadToEnd()} finally {$reader.Dispose()}
}
function Write-ZipText($zip,$name,$text) {
    $old=$zip.GetEntry($name);if($old){$old.Delete()}
    $writer=[IO.StreamWriter]::new($zip.CreateEntry($name).Open(),[Text.UTF8Encoding]::new($false))
    try {$writer.Write($text)} finally {$writer.Dispose()}
}
function Escape-Xml($value) {[Security.SecurityElement]::Escape($value)}
$zip=[IO.Compression.ZipFile]::Open($pending,[IO.Compression.ZipArchiveMode]::Update)
try {
    [xml]$xml=Read-ZipText $zip 'word/document.xml'
    [xml]$relationships=Read-ZipText $zip 'word/_rels/document.xml.rels'
    [xml]$types=Read-ZipText $zip '[Content_Types].xml'
    $ns=[Xml.XmlNamespaceManager]::new($xml.NameTable);$ns.AddNamespace('w','http://schemas.openxmlformats.org/wordprocessingml/2006/main')
    $old=$xml.SelectSingleNode('//w:sdt[w:sdtPr/w:tag[@w:val="ArchiveFeedbackMedia"]]',$ns)
    if($old){$old.ParentNode.RemoveChild($old)|Out-Null}
    foreach($relationship in @($relationships.DocumentElement.ChildNodes | Where-Object {$_.Id -like 'rIdFeedback*'})) {
        [void]$relationships.DocumentElement.RemoveChild($relationship)
    }
    foreach($mediaEntry in @($zip.Entries | Where-Object {$_.FullName -like 'word/media/feedback-*'})) {
        $mediaEntry.Delete()
    }
    $content=[Text.StringBuilder]::new()
    [void]$content.Append('<w:p><w:pPr><w:pStyle w:val="Heading2"/><w:keepNext/></w:pPr><w:r><w:t>Capturas y secuencias del prototipo jugable</w:t></w:r></w:p>')
    [void]$content.Append('<w:p><w:r><w:t>Capturas del prototipo en Unity. Las secuencias muestran el escritorio, la reconstrucción de la memoria y las interfaces de investigación en uso.</w:t></w:r></w:p>')
    [void]$content.Append('<w:p><w:r><w:t>Controles actuales: WASD y mouse para explorar; Ctrl izquierdo para agacharse; E para interactuar; G para elegir equipo; TAB para consultar evidencias y reconstrucción. La UV revela residuos fluorescentes y el pincel revela huellas latentes. El PIN se consulta en una pegatina junto al teléfono, separado de la nota de Julián.</w:t></w:r></w:p>')
    [void]$content.Append('<w:p><w:r><w:t>El video explicativo tiene treinta capítulos y dura 3:30, en 1920 × 1080 a 30 fps, sin sonido. Explica objetivo, herramientas, teléfono, recuerdos eco, conexiones, reconstrucción e informe; muestra una acción grabada en el editor por capítulo.</w:t></w:r></w:p>')
    [void]$content.Append('<w:p><w:r><w:t>La telemetría local permite analizar pistas más y menos recogidas, tiempo hasta resolver, etapas alcanzadas, visitas, ayudas e intentos. Los datos de pruebas automáticas se separan de las partidas normales y no representan estadísticas de jugadores. Consultar Docs/Telemetry.md para generar el informe HTML y los CSV.</w:t></w:r></w:p>')
    $captures=[ordered]@{
        'desktop'='Ordenador de la oficina: escritorio físico y cierre de sesión.'
        'house'='Casa Herrera: exploración de la primera memoria.'
        'phone-voice'='Teléfono: nota de voz reproducible con transcripción.'
        'reconstruction'='Libreta: reconstrucción de la secuencia de salida.'
        'salas-computer'='Oficina de Salas: documentos y registro de comprobantes.'
        'pause-options'='Opciones de pausa de una memoria.'
        'board'='Pizarrón: fotografías ampliadas y guía para conectar pruebas.'
        'case-report'='Ficha final: hipótesis y envío del informe de investigación.'
    }
    $animated = @{desktop='escritorio';house='reconstruccion';'phone-voice'='Acciones/la-transcripcion';reconstruction='Acciones/reconstruccion';'salas-computer'='Acciones/el-equipo-de-salas';'pause-options'='Acciones/opciones-de-pausa';'case-report'='Acciones/presentar-el-informe'}
    if (!($types.DocumentElement.ChildNodes | Where-Object {$_.Extension -eq 'gif'})) {
        $type=$types.CreateElement('Default',$types.DocumentElement.NamespaceURI)
        $type.SetAttribute('Extension','gif')
        $type.SetAttribute('ContentType','image/gif')
        $types.DocumentElement.AppendChild($type)|Out-Null
    }
    $index=0
    foreach($name in $captures.Keys) {
        $path=Join-Path $root "$CaptureDirectory/$name.png"
        if(!(Test-Path -LiteralPath $path)){throw "Falta la captura $path"}
        $index++;$rid="rIdFeedbackImage$index";$media="feedback-$name.png"
        if ($animated.ContainsKey($name)) {
            $path=Join-Path $root ('Docs/Media/'+$animated[$name]+'.gif')
            $media='feedback-'+$name+'.gif'
        }
        $oldEntry=$zip.GetEntry("word/media/$media");if($oldEntry){$oldEntry.Delete()}
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$path,"word/media/$media")|Out-Null
        $image=[Drawing.Image]::FromFile($path)
        try {$width=5200000;$height=[long]($width*$image.Height/$image.Width)} finally {$image.Dispose()}
        $relationship=$relationships.CreateElement('Relationship',$relationships.DocumentElement.NamespaceURI)
        $relationship.SetAttribute('Id',$rid);$relationship.SetAttribute('Type','http://schemas.openxmlformats.org/officeDocument/2006/relationships/image');$relationship.SetAttribute('Target',"media/$media")
        $existing=$relationships.DocumentElement.ChildNodes | Where-Object {$_.Id -eq $rid};foreach($item in $existing){$relationships.DocumentElement.RemoveChild($item)|Out-Null}
        $relationships.DocumentElement.AppendChild($relationship)|Out-Null
        [void]$content.Append("<w:p><w:pPr><w:keepNext/></w:pPr><w:r><w:rPr><w:b/></w:rPr><w:t>$(Escape-Xml $captures[$name])</w:t></w:r></w:p>")
        [void]$content.Append(@"
<w:p><w:r><w:drawing><wp:inline><wp:extent cx="$width" cy="$height"/><wp:docPr id="$(900+$index)" name="$media"/><a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture"><pic:pic><pic:nvPicPr><pic:cNvPr id="0" name="$media"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed="$rid"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="$width" cy="$height"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>
"@)
    }
    $links=[ordered]@{'escritorio.gif'='GIF: escritorio de investigación';'reconstruccion.gif'='GIF: reconstrucción de la memoria';'ArchiveNull_Explicativo.mp4'='Video explicativo sin sonido'}
    foreach($file in $links.Keys) {
        if(!(Test-Path (Join-Path $root "Docs/Media/$file"))){throw "Falta el archivo multimedia $file"}
        $rid="rIdFeedbackMedia$index";$index++
        $relationship=$relationships.CreateElement('Relationship',$relationships.DocumentElement.NamespaceURI);$relationship.SetAttribute('Id',$rid);$relationship.SetAttribute('Type','http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink');$relationship.SetAttribute('Target',"../../../Docs/Media/$file");$relationship.SetAttribute('TargetMode','External')
        $existing=$relationships.DocumentElement.ChildNodes | Where-Object {$_.Id -eq $rid};foreach($item in $existing){$relationships.DocumentElement.RemoveChild($item)|Out-Null};$relationships.DocumentElement.AppendChild($relationship)|Out-Null
        [void]$content.Append("<w:p><w:hyperlink r:id=`"$rid`"><w:r><w:rPr><w:color w:val=`"0563C1`"/><w:u w:val=`"single`"/></w:rPr><w:t>$(Escape-Xml $links[$file])</w:t></w:r></w:hyperlink></w:p>")
    }
    [xml]$fragment=@"
<w:sdt xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture"><w:sdtPr><w:tag w:val="ArchiveFeedbackMedia"/></w:sdtPr><w:sdtContent>$content</w:sdtContent></w:sdt>
"@
    $body=$xml.SelectSingleNode('//w:body',$ns)
    $situations=$null
    $nextSection=$null
    $imageDescription=$null
    foreach($paragraph in $body.SelectNodes('w:p',$ns)) {
        $title=($paragraph.SelectNodes('.//w:t',$ns) | ForEach-Object InnerText) -join ''
        if($title -eq '2.2 Situaciones interesantes variadas'){ $situations=$paragraph }
        if($title.Trim() -eq '2.4 Gesto'){ $nextSection=$paragraph; break }
        if($title.StartsWith('La imagen resume el flujo visual')){ $imageDescription=$paragraph }
    }
    if(!$situations -or !$nextSection){throw 'No se encontraron las secciones 2.2 y 2.4 del GDD'}
    $legacyPictures=@()
    for($child=$situations.NextSibling;$child -and $child -ne $nextSection;$child=$child.NextSibling) {
        if($child.SelectSingleNode('.//w:object',$ns)){ $legacyPictures+=$child }
    }
    foreach($picture in $legacyPictures) { [void]$body.RemoveChild($picture) }
    if($imageDescription) {
        $imageDescription.SelectSingleNode('.//w:t',$ns).InnerText='Las capturas muestran el flujo visual del juego implementado, desde la memoria doméstica hasta el análisis de las evidencias en la oficina.'
    }
    $node=$xml.ImportNode($fragment.DocumentElement,$true)
    [void]$body.InsertBefore($node,$nextSection)

    if(!@($types.Types.Default | Where-Object Extension -eq 'png').Count){$type=$types.CreateElement('Default',$types.DocumentElement.NamespaceURI);$type.SetAttribute('Extension','png');$type.SetAttribute('ContentType','image/png');$types.DocumentElement.AppendChild($type)|Out-Null}
    Write-ZipText $zip 'word/document.xml' $xml.OuterXml
    Write-ZipText $zip 'word/_rels/document.xml.rels' $relationships.OuterXml
    Write-ZipText $zip '[Content_Types].xml' $types.OuterXml
} finally {$zip.Dispose()}
Copy-Item -LiteralPath $pending -Destination $document -Force
Write-Output "GDD actualizado: $($captures.Count) capturas y $($links.Count) enlaces multimedia."
