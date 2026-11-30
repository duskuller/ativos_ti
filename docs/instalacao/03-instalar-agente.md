# 3. Instalar o agente (NetMap Agent)

O agente é quem **testa** os links e equipamentos a cada 5 segundos e manda o resultado ao site.
Sem ele, o painel não sabe de nada (e mostra **"Nenhum agente instalado"** ou **"Monitoramento parado"**).

Tempo estimado: 10 minutos.

## Onde instalar

Num servidor da matriz que **enxerga as filiais** pela VPN/MPLS. Pode (e normalmente é) o mesmo servidor do IIS.

Teste rápido nesse servidor, no Prompt de Comando:

```bat
ping 10.20.1.1
```

(troque pelo IP do roteador de uma filial). Se responder, é um bom lugar para o agente.

## Passo 1 — Criar a chave do agente no NetMap

1. Abra o NetMap no navegador e entre como administrador.
2. Vá em menu lateral **Agentes** → botão **Novo agente**.
3. Dê um nome (ex.: `Agente Matriz`) e confirme.
4. **Copie a chave que aparece.** Ela é mostrada **uma única vez**.
   Se perder, apague o agente e crie outro.

## Passo 2 — Copiar o pacote

1. Copie o `NetMap-Agent.zip` para o servidor (ex.: `C:\Temp`).
2. Botão direito → **Propriedades** → **Desbloquear** (se aparecer) → **OK**.
3. Botão direito → **Extrair Tudo...** → `C:\Temp\NetMap-Agent`.

## Passo 3 — Instalar o serviço

1. Abra o **Windows PowerShell como administrador**.
2. Rode (troque o endereço e a chave):

   ```powershell
   cd C:\Temp\NetMap-Agent
   powershell -ExecutionPolicy Bypass -File .\install-agent.ps1 `
       -ServerUrl 'http://netmap.empresa.local' `
       -Key 'COLE_A_CHAVE_AQUI'
   ```

O script:

- [ ] copia o agente para `C:\NetMap\agent`;
- [ ] grava `C:\NetMap\agent\appsettings.json` com o endereço e a chave;
- [ ] cria o serviço **NetMap Agent** com **início automático**;
- [ ] configura para **reiniciar sozinho** se falhar;
- [ ] inicia o serviço e testa o acesso ao site.

### Sobre o endereço (`-ServerUrl`)

Use **o mesmo endereço que você abre no navegador** (ex.: `http://netmap.empresa.local`).
Se o site foi instalado com nome (`-HostName`), `http://localhost` **não** funciona,
mesmo com o agente no mesmo servidor.

Se o NetMap usa HTTPS com certificado **autoassinado**, acrescente `-IgnoreTlsErrors`.

## Passo 4 — Conferir

1. No NetMap, no menu **Agentes**, o agente deve aparecer **online** em até 1 minuto.
2. Para ver o serviço: tecla **Windows + R** → `services.msc` → procure **NetMap Agent** →
   *Status*: **Em Execução**, *Tipo de Inicialização*: **Automático**.

Pelo PowerShell:

```powershell
Get-Service NetMapAgent
Restart-Service NetMapAgent     # reiniciar
```

## Configurações do agente

Arquivo `C:\NetMap\agent\appsettings.json`, seção `Agent`:

| Item | Padrão | Para que serve |
|---|---|---|
| `ServerUrl` | — | Endereço do NetMap. |
| `Key` | — | Chave criada no menu Agentes → Novo agente. |
| `MaxParallelChecks` | `64` | Quantos testes ao mesmo tempo. Aumente só se tiver muitos equipamentos (centenas). |
| `IgnoreTlsErrors` | `false` | `true` só para certificado autoassinado. |

Depois de editar, reinicie o serviço (`Restart-Service NetMapAgent`).

> A lista de equipamentos **não** fica no agente: ele baixa do site a cada 30 segundos.
> Cadastrou um equipamento novo? Em até 30 segundos ele já está sendo testado.

## Firewall e rede

- **Saída** do servidor do agente: ping (ICMP), SNMP (UDP 161) e as portas TCP cadastradas.
  No Firewall do Windows as saídas normalmente já são permitidas.
- **Firewalls/roteadores das filiais**: precisam permitir ping e SNMP vindos do IP do servidor do agente.
- **Equipamentos com SNMP**: a *community* (ex.: `public`) cadastrada no NetMap precisa ser a mesma
  do equipamento, e a ACL do SNMP precisa aceitar o IP do agente.

## Atualizar o agente

Extraia o novo `NetMap-Agent.zip` e rode **sem parâmetros** (a configuração atual é mantida):

```powershell
cd C:\Temp\NetMap-Agent-novo
powershell -ExecutionPolicy Bypass -File .\install-agent.ps1
```

## Desinstalar

Rode de **fora** da pasta `C:\NetMap\agent` (por exemplo, da pasta onde extraiu o zip):

```powershell
cd C:\Temp\NetMap-Agent
powershell -ExecutionPolicy Bypass -File .\uninstall-agent.ps1 -RemoveFiles
```

Depois apague o agente no menu **Agentes** para invalidar a chave.

Próximo passo: [Primeiro acesso e cadastros](04-primeiro-acesso.md).
