# 15 — Antenas Wi-Fi (ExtremeCloud IQ): aparelhos por antena e mapa de calor

O Ativos TI lê na nuvem **ExtremeCloud IQ** quantos aparelhos (celulares, notebooks…) estão ligados em cada antena e mostra:

- o **mapa de calor** na planta baixa de cada andar, na página da filial;
- a visão **Wi-Fi** no painel e na TV (andares trocando a cada 20 segundos, faixa vermelha quando uma antena está cheia);
- a linha **"Wi-Fi: 90 aparelhos · AP-SALAO cheia"** no cartão da filial;
- o **relatório de horário de pico** (Relatórios → Wi-Fi), com exportação para Excel.

Cores: **verde até 20** aparelhos, **laranja de 21 a 40**, **vermelho acima de 40** ("cheia"). Dá para mudar por antena.

## Antes de começar

- Quem lê o ExtremeCloud IQ é o **servidor** do Ativos TI (não o agente). Ele precisa sair para a internet em
  **`api.extremecloudiq.com`, porta 443 (HTTPS)**. Se houver proxy/firewall de saída, libere esse endereço.
- As antenas precisam estar cadastradas em **Equipamentos** (tipo **Antena / Access Point**), na filial certa. O Ativos TI
  liga cada antena da nuvem ao equipamento pelo **nº de série**, depois pelo **IP**, depois pelo **nome**.
  Dica: preencha o nº de série no cadastro do equipamento.

## 1. Gerar a chave da API no ExtremeCloud IQ

1. Entre no ExtremeCloud IQ com um usuário administrador.
2. Vá em **Global Settings → API Token Management** (em versões mais novas: **Administration → API Token**).
3. Crie uma chave com permissão de **leitura de equipamentos e clientes** e copie.

## 2. Ligar a leitura no Ativos TI

1. **Configurações → Antenas (Wi-Fi)**.
2. Cole a chave em **Chave da API do ExtremeCloud IQ** e clique em **Salvar e testar**. A chave fica guardada cifrada e
   nunca volta para a tela.
3. Ligue **Ler o ExtremeCloud IQ a cada 5 minutos**.
4. Confira **Situação**: "Funcionando", quantas antenas foram encontradas e quantas foram ligadas a equipamentos.
   A tabela **Antenas encontradas** mostra as que ainda não acharam equipamento (nome, IP, nº de série): cadastre-as ou
   corrija o cadastro e clique em **Ler agora**.

> Mensagem "A chave da API foi recusada": gere outra chave e cole de novo.

## 3. Enviar a planta e posicionar as antenas

1. Abra a filial (Painel → clique na filial) e desça até **Wi-Fi**.
2. **Adicionar planta**: imagem (PNG, JPG) ou **PDF** — cada página do PDF vira um andar (até 10 páginas por arquivo).
   Dê nome ao andar (ex.: "Térreo", "1º andar").
3. Clique em **Posicionar antenas**, escolha a antena na lista **Fora da planta** e clique no lugar dela na planta.
   Para ajustar, **arraste** a antena. **Salvar** quando terminar.
4. Pronto: o mapa de calor aparece e a visão **Wi-Fi** passa a existir no painel e na TV.

Na planta: **Renomear**, **Trocar imagem** (as antenas continuam no lugar) e **Excluir planta**.
O controle de **horário** mostra como estava o Wi-Fi nas últimas 24 horas.

## 4. Mudar o limite de uma antena

Clique na antena (no mapa ou na lista) → **editar** → **Laranja acima de** e **Cheia acima de**. Útil para antenas de
auditório ou salão, que aguentam mais aparelhos. **Voltar ao padrão (20/40)** desfaz.

## 5. Relatório de horário de pico

**Relatórios → Wi-Fi**: escolha o período (e, se quiser, a filial). Mostra o horário mais cheio, a grade dia da semana ×
hora (quanto mais escuro, mais aparelhos) e a tabela por antena (média, pico e quando). **Exportar** gera a planilha.
O histórico fica guardado por **90 dias**.

## Dúvidas comuns

- **A antena aparece "sem leitura"**: a última leitura tem mais de 20 minutos (servidor sem internet, chave recusada ou
  leitura desligada). Veja a **Situação** em Configurações → Antenas.
- **Antena desconectada na nuvem** aparece com **×** e conta 0 aparelhos.
- **A visão Wi-Fi não aparece na TV**: só aparece depois que pelo menos uma antena foi posicionada numa planta.
  Para a TV abrir direto nela, use `&visao=wifi` no link (veja [TV em modo painel](06-tv-modo-painel.md)).
