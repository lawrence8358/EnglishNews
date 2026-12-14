export const avatars = [
  ['m1-avatar-girl.webp', '女孩'], ['m2-avatar-boy.webp', '男孩'],
  ['m3-avatar-mom.webp', '媽媽'], ['m4-avatar-dad.webp', '爸爸'],
  ['m5-avatar-grandpa.webp', '爺爺'], ['m6-avatar-grandma.webp', '奶奶'],
  ['m7-avatar-teen-girl.webp', '國高中女生'], ['m8-avatar-teen-boy.webp', '國高中男生'],
  ['m9-avatar-cat.webp', '貓咪'], ['m10-avatar-dog.webp', '小狗'],
  ['m11-avatar-rabbit.webp', '兔子'], ['m12-avatar-bear.webp', '熊'],
  ['m13-avatar-fox.webp', '狐狸'], ['m14-avatar-owl.webp', '貓頭鷹'],
  ['m15-avatar-panda.webp', '熊貓'], ['m16-avatar-penguin.webp', '企鵝'],
  ['m17-avatar-hedgehog.webp', '刺蝟'], ['m18-avatar-shiba.webp', '柴犬'],
  ['m19-avatar-squirrel.webp', '松鼠'], ['m20-avatar-koala.webp', '無尾熊'],
  ['m21-avatar-otter.webp', '水獺'], ['m22-avatar-deer.webp', '小鹿'],
  ['m23-avatar-seal.webp', '海豹'], ['m24-avatar-hamster.webp', '倉鼠'],
].map(([file, label]) => ({ src: `/images/${file}`, label }))

export const avatarGroups = [
  { label: '人物', choices: avatars.slice(0, 8).map((avatar, index) => ({ ...avatar, index })) },
  { label: '動物', choices: avatars.slice(8).map((avatar, index) => ({ ...avatar, index: index + 8 })) },
]

export function avatarSrc(index = 0) { return avatars[index]?.src ?? avatars[0]!.src }
