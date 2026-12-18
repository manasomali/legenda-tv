# LegendaTV

Programa para Windows que deixa uma única legenda em português em cada vídeo, para assistir na TV pelo pendrive, inclusive em TVs antigas. A legenda vem do `.srt` ao lado do vídeo ou, se não houver `.srt`, é a legenda em português do Brasil que o vídeo já tem; forçadas e de Portugal não contam. Ela fica como a faixa "Português (Brasil)", ligada por padrão, e as outras legendas saem. Vídeo e áudio são copiados sem recodificar. Com as opções ligadas, o áudio que a TV pode não tocar (AC3, E-AC3, DTS, TrueHD ou qualquer um com mais de dois canais) vira AAC estéreo, e o vídeo que ela pode não decodificar (HEVC, 10 bits, acima de 1080p ou HDR, que dão tela preta com som) vira H.264 8 bits de até 1080p em SDR, pela placa de vídeo quando há uma que o ffmpeg use (NVENC, AMF ou Quick Sync) e, senão, pelo processador (libx264). Outra opção manda para a Lixeira cada `.srt` que já entrou no vídeo.

O guia para quem só vai usar o programa está em [LEIA-ME.txt](LEIA-ME.txt).

## Requisitos

- Windows 10 ou 11, 64 bits. O .NET Framework 4.8 e o compilador C# (`csc.exe`) já vêm no Windows.
- `ffmpeg.exe` e `ffprobe.exe`. Por padrão o `build.cmd` copia os do Chocolatey (`choco install ffmpeg`); para usar outros, defina `FFMPEG_DIR` com a pasta deles.

## Compilar

```bat
build.cmd
```

Gera `dist\LegendaTV\` com `LegendaTV.exe`, `ffmpeg.exe`, `ffprobe.exe` e `LEIA-ME.txt`, além da licença e do README do ffmpeg (`ffmpeg-LICENSE.txt` e `ffmpeg-README.txt`), que vão junto porque a pasta redistribui o ffmpeg, que é GPL v3. Essa pasta é o programa completo e pode ser copiada para qualquer lugar. `dist\` e `obj\` ficam fora do git.

Para gravar uma versão no `.exe` (nas propriedades do arquivo e no título da janela), defina `LEGENDATV_VERSION` no formato `X.Y.Z` antes do build. Sem ela, a versão é `0.0.0`.

O build usa `/warnaserror+`, então qualquer aviso do compilador o interrompe. O código é C# 5, o que o `csc.exe` do .NET Framework aceita: sem interpolação de strings, `?.` ou `nameof`.

## Estrutura

| Arquivo | O que faz |
|---|---|
| `src/Processor.cs` | Acha os vídeos e a legenda de cada um (o `.srt` ou a faixa em português do próprio vídeo), monta o comando do ffmpeg, confere o arquivo novo e só então substitui o original. Não depende da janela. |
| `src/MainForm.cs` | A janela: layout, estados (escolher pasta, processando, concluído) e registro. |
| `src/Controls.cs` | Controles desenhados à mão: área da pasta, chaves, botões, barra de progresso e totais. |
| `src/Theme.cs` | Cores dos temas claro, escuro e alto contraste; escala de DPI e fontes. |
| `src/Settings.cs` | Guarda as chaves de opção em `HKCU\Software\LegendaTV`, para a janela abrir como foi deixada. |
| `src/FolderPicker.cs` | A janela de escolher pasta no estilo do Explorer. |
| `src/Logo.cs`, `src/Shapes.cs` | O desenho do logo e as formas arredondadas. |
| `tools/MakeIcon.cs` | Gera o `.ico` a partir de `src/Logo.cs` durante o build. |
| `.github/workflows/build.yaml` | O CI: compila, empacota e publica as releases. |

## CI e releases

Cada push na `main` e cada pull request rodam o `build.cmd` no Windows, com o mesmo ffmpeg 7.0.0 do Chocolatey, e guardam a pasta compactada como artefato da execução.

Para publicar uma versão, crie e envie uma tag `vX.Y.Z`:

```bash
git tag v1.0.0
git push origin v1.0.0
```

O workflow compila com essa versão, confere que o `.exe` a registra e cria a release `v1.0.0` com o `LegendaTV-1.0.0.zip` anexado. As notas da release explicam como instalar e são seguidas pela lista de mudanças gerada pelo GitHub.

## Testar

Não há testes automatizados. Para conferir uma mudança, rode o `build.cmd`, abra o `LegendaTV.exe` numa pasta de teste e confira o registro e os totais. Use cópias dos vídeos, porque o programa substitui os originais.
