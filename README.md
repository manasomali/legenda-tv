# LegendaTV

Programa para Windows que deixa o `.srt` de cada vídeo como a única legenda do arquivo, para assistir na TV pelo pendrive, inclusive em TVs antigas. A legenda entra como a faixa "Português (Brasil)", ligada por padrão, e as outras legendas saem. Vídeo e áudio são copiados sem recodificar; o áudio só é convertido para AC3 se essa opção estiver ligada.

O guia para quem só vai usar o programa está em [LEIA-ME.txt](LEIA-ME.txt).

## Requisitos

- Windows 10 ou 11, 64 bits. O .NET Framework 4.8 e o compilador C# (`csc.exe`) já vêm no Windows.
- `ffmpeg.exe` e `ffprobe.exe`. Por padrão o `build.cmd` copia os do Chocolatey (`choco install ffmpeg`); para usar outros, defina `FFMPEG_DIR` com a pasta deles.

## Compilar

```bat
build.cmd
```

Gera `dist\LegendaTV\` com `LegendaTV.exe`, `ffmpeg.exe`, `ffprobe.exe` e `LEIA-ME.txt`. Essa pasta é o programa completo e pode ser copiada para qualquer lugar. `dist\` e `obj\` ficam fora do git.

O build usa `/warnaserror+`, então qualquer aviso do compilador o interrompe. O código é C# 5, o que o `csc.exe` do .NET Framework aceita: sem interpolação de strings, `?.` ou `nameof`.

## Estrutura

| Arquivo | O que faz |
|---|---|
| `src/Processor.cs` | Acha os vídeos e o `.srt` de cada um, monta o comando do ffmpeg, confere o arquivo novo e só então substitui o original. Não depende da janela. |
| `src/MainForm.cs` | A janela: layout, estados (escolher pasta, processando, concluído) e registro. |
| `src/Controls.cs` | Controles desenhados à mão: área da pasta, chaves, botões, barra de progresso e totais. |
| `src/Theme.cs` | Cores dos temas claro, escuro e alto contraste; escala de DPI e fontes. |
| `src/FolderPicker.cs` | A janela de escolher pasta no estilo do Explorer. |
| `src/Logo.cs`, `src/Shapes.cs` | O desenho do logo e as formas arredondadas. |
| `tools/MakeIcon.cs` | Gera o `.ico` a partir de `src/Logo.cs` durante o build. |

## Testar

Não há testes automatizados. Para conferir uma mudança, rode o `build.cmd`, abra o `LegendaTV.exe` numa pasta de teste e confira o registro e os totais. Use cópias dos vídeos, porque o programa substitui os originais.
