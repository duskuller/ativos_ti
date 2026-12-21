# 6. TV em modo painel

O painel da TV mostra as filiais e os equipamentos com problema (ou o mapa), em tela cheia,
**sem pedir senha** e atualizando sozinho em tempo real. O logotipo e o nome da empresa aparecem no topo.

## O que a TV precisa

- [ ] Um computador ligado à TV (mini PC, notebook, PC antigo) ou uma TV com navegador moderno.
- [ ] Navegador **Microsoft Edge** ou **Google Chrome**.
- [ ] Acesso ao Ativos TI (rede interna, ou internet se estiver numa VPS) **e à internet** se for usar a visão
  **Mapa** (as imagens do mapa vêm da internet).

## 1. Pegar o link da TV

No Ativos TI: **Configurações** → **Link da TV** → **Copiar**.
O link é parecido com `http://ativosti.empresa.local/api/tv/enter?k=XXXXXXXX`
(na VPS: `https://ativosti.suaempresa.com.br/api/tv/enter?k=XXXXXXXX`).

> Quem tiver o link vê o painel (somente leitura). Se ele vazar, use **Gerar novo link** e atualize a TV.

### Escolher a visão da TV

A TV tem três visões (botões no topo da tela), e uma quarta quando há antenas Wi-Fi na planta:

- **Destaques** (padrão): o problema mais grave em destaque, as filiais com problema em cartões e as filiais OK em verde no rodapé.
- **Completa**: todas as filiais na tela; as com problema em cartões com as subcategorias (Links, Impressoras, Telefones…)
  e as OK em blocos verdes.
- **Mapa**: o mapa com as filiais ligadas à matriz.
- **Wi-Fi** (só aparece com antenas posicionadas na planta): mapa de calor de cada andar, trocando a cada 20 segundos, com o
  total de aparelhos e a faixa vermelha **"AP-X cheia · N aparelhos"**. Veja [Antenas Wi-Fi](15-antenas-wifi.md).

Ao lado das visões fica o botão **☾ / ☀** que alterna entre **modo claro** e **modo escuro** (muitas TVs de NOC ficam
melhor no escuro). A escolha fica guardada no navegador da TV.

### Quadro "SLA · prazos" (opcional)

Em **Configurações → SLA** dá para ligar o quadro **"SLA · prazos"** na TV (vem **desligado**). Ligado, as visões
Destaques e Completa mostram até 5 incidentes abertos, o que vence primeiro à frente, com o tempo que falta; o título
mostra o total de abertos e de vencidos. Sem incidente aberto, o quadro não aparece. Veja [SLA de incidentes](10-sla.md).

Para a TV já abrir numa visão, acrescente ao final do link: `&visao=destaques`, `&visao=completa`, `&visao=mapa` ou `&visao=wifi`
(ex.: `http://ativosti.empresa.local/api/tv/enter?k=XXXX&visao=completa`). A escolha também fica guardada no navegador da TV.

## 2. Jeito simples: tela cheia

1. Abra o link no navegador da TV.
2. Aperte **F11** (tela cheia). Para sair, **F11** de novo.

## 3. Jeito recomendado: modo quiosque (abre sozinho ao ligar)

O modo quiosque do Edge abre direto em tela cheia, sem barras, e volta mesmo se alguém fechar.

### Criar o atalho

1. Na área de trabalho do computador da TV: botão direito → **Novo** → **Atalho**.
2. Em "Digite o local do item", cole (troque o link):

   ```
   "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" --kiosk "http://ativosti.empresa.local/api/tv/enter?k=XXXXXXXX&visao=destaques" --edge-kiosk-type=fullscreen --no-first-run
   ```

3. **Avançar** → nome `Painel Ativos TI` → **Concluir**.
4. Dê dois cliques para testar. Para sair do quiosque: **Alt + F4**.

### Abrir sozinho quando o Windows ligar

1. Tecla **Windows + R** → digite `shell:startup` → **OK**.
2. Copie o atalho `Painel Ativos TI` para essa pasta.
3. (Recomendado) Configure o login automático do usuário da TV, para o painel subir sozinho após quedas de energia.

## 4. Não deixar a tela apagar

No computador da TV:

1. **Configurações** → **Sistema** → **Energia** (ou **Energia e bateria**) → **Tela e suspensão**.
2. "Desligar minha tela após": **Nunca**.
3. "Colocar meu dispositivo em suspensão após": **Nunca**.
4. Desative a proteção de tela: **Configurações** → **Personalização** → **Tela de bloqueio** → **Proteção de tela** → **(Nenhum)**.

Pelo Prompt de Comando como administrador (mesmo efeito):

```bat
powercfg /change monitor-timeout-ac 0
powercfg /change standby-timeout-ac 0
```

Se a empresa aplica bloqueio de tela por GPO, peça uma exceção para o computador da TV.

## Dicas

- **Resolução**: o painel foi feito para TV Full HD (1920×1080) ou 4K. Ajuste o zoom do navegador
  (**Ctrl +** / **Ctrl −**) se os textos ficarem grandes ou pequenos demais.
- **Faixa vermelha "Monitoramento parado"**: o agente parou de mandar sinal. Não confie no verde até ela sumir.
- **Mapa sem fundo (cinza)**: a TV está sem internet — o painel funciona, mas sem as imagens do mapa.
- **Tipos que não aparecem**: confira **Configurações → O que monitorar** — tipos desmarcados somem da TV.
- **Abriu a tela de login**: o link da TV foi trocado (**Gerar novo link**). Copie o novo link e atualize o atalho.
- O painel se reconecta sozinho se a rede ou o servidor cair por um momento.
