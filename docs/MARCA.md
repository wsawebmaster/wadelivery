# Marca WaDelivery

Logo oficial escolhido em 09/12/2026 (opção C, "Pedido confirmado"): um balão de conversa com o ✓ de pedido certo e o selo laranja de novo pedido no canto, separado do balão por um respiro transparente. Os arquivos ficam em `public/brand/` e são servidos em `/brand/...`.

## Arquivos

| Arquivo | Uso |
|---|---|
| `wadelivery-logo.svg` | Logo principal (símbolo + nome) em fundo claro |
| `wadelivery-logo-fundo-escuro.svg` | Logo em fundo escuro (azul claro + branco) |
| `wadelivery-logo-branco.svg` / `-preto.svg` | Uma cor só: sobre fotos, fundos coloridos, gravação, carimbo |
| `wadelivery-simbolo.svg` (+ `-fundo-escuro`, `-branco`, `-preto`) | Só o símbolo: avatar, favicon, espaços pequenos (no 16 px o selo fica discreto, o ✓ continua legível) |
| `wadelivery-icone-app.svg` | Ícone de app (quadrado azul arredondado com o símbolo branco) |
| `favicon.ico` | Favicon 32 px |
| `png/wadelivery-compartilhar-1200x630.png` | Prévia de link (WhatsApp, Facebook, Instagram, LinkedIn, X): fundo tinta, logo para fundo escuro, "Delivery sem comissão" e selo "Teste grátis". A mesma arte está em `app/opengraph-image.png` e `app/twitter-image.png` (o Next gera as meta tags `og:image`/`twitter:image` em todas as páginas; `/criar-loja`, que define o próprio `openGraph`, aponta para o arquivo de `public/brand`). Trocou a arte? Troque os três. |
| `png/` | Os mesmos em PNG transparente: logos com 1200 px de largura; símbolo 512/32/16; ícone de app 1024/512/192/180 (Apple)/32/16 |

O nome "WaDelivery" está em contorno (Sora ExtraBold, espaçamento −3%): os arquivos não dependem da fonte instalada. A Sora é livre (SIL Open Font License).

## Cores

| Cor | Hex | Onde |
|---|---|---|
| Azul WaDelivery | `#1F6FEB` | Balão e "Delivery" em fundo claro |
| Azul claro | `#4D9FFF` | Balão e "Delivery" em fundo escuro |
| Laranja | `#FFB020` | O selo de novo pedido (único detalhe de destaque) |
| Tinta | `#0B1220` | "Wa" em fundo claro; fundo escuro padrão |

São as mesmas cores da landing (`--brand`, `--brand-light`, `--accent` em `app/globals.css`).

## Regras de uso

- **Área de proteção:** deixe livre em volta do logo pelo menos o diâmetro do selo laranja (cerca de 1/4 da altura do símbolo).
- **Tamanho mínimo:** logo completo com 100 px (ou 25 mm) de largura; abaixo disso, use só o símbolo, que é legível até 16 px.
- **Não faça:** esticar ou girar; trocar as cores fora das versões acima; colocar o logo colorido sobre fundo azul (use a versão branca); adicionar sombra, contorno ou efeitos; refazer o nome com outra fonte.
- **Não usar o verde nem o telefone do WhatsApp** junto do logo: a marca WhatsApp é da Meta. Para citar o WhatsApp em material, escreva o nome por extenso.

## Geometria do símbolo (grade 64 × 64)

Para recriar ou ajustar o símbolo sem o arquivo:

- Balão: `M18 8H44A14 14 0 0 1 58 22V38A14 14 0 0 1 44 52H27L14 61V51.2A14 14 0 0 1 4 38V22A14 14 0 0 1 18 8Z`
- ✓ (traço de 6, pontas e cantos arredondados): `M19 30.5L27.5 39L44.5 22`
- Selo laranja: círculo em (54, 10), raio 8; o balão é recortado por um círculo de raio 10,5 no mesmo centro (o respiro).
- Uma cor só: o ✓ vira recorte (vazado) no balão.
- Logo completo: símbolo de 64 de altura, 14 de espaço, nome em corpo 31 com o centro das maiúsculas na altura y = 30 (o centro do corpo do balão).
