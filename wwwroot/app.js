const $ = (id) => {
  return document.getElementById(id);
};

const state = { chats: [], current: null, image: null, busy: false };
const sidebar = $('sidebar');

function newChat() {
  const chat = {
    id: crypto.randomUUID ? crypto.randomUUID() : String(Date.now()) + Math.random(),
    title: '新的对话',
    messages: [],
  };
  state.chats.unshift(chat);
  state.current = chat;
  state.image = null;
  $('preview').hidden = true;
  $('imageInput').value = '';
  $('prompt').value = '';
  sidebar.classList.remove('open');
  render();
}

function describeToolRun({ name, output }) {
  const labels = {
    calculate: '本地计算器',
    lookup_word: '英语词典',
    date_math: '日期计算',
  };
  const label = labels[name] ?? name;

  if (output.error) {
    const word = output.word ? output.word + ' · ' : '';
    return label + '提示：' + word + output.error;
  }

  switch (name) {
    case 'calculate':
      return `${label}：${output.expression} = ${output.result}`;
    case 'lookup_word':
      return `${label}：${output.word} · ${output.meaning}\n${output.example}`;
    case 'date_math': {
      const date = `${output.date}（${output.weekday} / ${output.weekdayEnglish}）`;
      if (output.days == null) {
        return `${label}：${date}`;
      }

      if (output.days === 0) {
        return `${label}：${date}，相差 0 天`;
      }

      const direction = output.days > 0 ? '后' : '前';
      return `${label}：${output.start} 往${direction} ${Math.abs(output.days)} 天 → ${date}`;
    }
    default:
      return label;
  }
}

function render() {
  $('conversations').replaceChildren();

  for (const chat of state.chats) {
    const button = document.createElement('button');
    button.className = 'conversation' + (chat === state.current ? ' active' : '');
    button.textContent = '☰  ' + chat.title;
    button.onclick = () => {
      state.current = chat;
      sidebar.classList.remove('open');
      render();
    };
    $('conversations').append(button);
  }

  $('chatTitle').textContent = state.current.title;
  $('welcome').hidden = state.current.messages.length > 0;

  const container = $('messages');
  container.replaceChildren();

  for (const message of state.current.messages) {
    const row = document.createElement('div');
    row.className = 'message ' + message.role;

    const avatar = document.createElement('div');
    avatar.className = 'avatar';
    avatar.textContent = message.role === 'user' ? '☺' : '✳';

    const body = document.createElement('div');
    body.className = 'message-body';

    const label = document.createElement('div');
    label.className = 'message-label';
    label.textContent = message.role === 'user' ? '你' : '学习助手';

    const bubble = document.createElement('div');
    bubble.className = 'bubble' + (message.error ? ' error' : '');
    if (message.image) {
      const img = document.createElement('img');
      img.src = 'data:image/jpeg;base64,' + message.image;
      img.alt = '上传的题目图片';
      bubble.append(img);
    }

    // Render simple bold text without interpreting model output as HTML.
    const parts = message.content.split(/(\*\*[^*\n]+\*\*)/g);
    for (const part of parts) {
      if (part.startsWith('**') && part.endsWith('**') && part.length > 4) {
        const strong = document.createElement('strong');
        strong.textContent = part.slice(2, -2);
        bubble.append(strong);
      } else {
        bubble.append(document.createTextNode(part));
      }
    }

    body.append(label);

    // 只展示后端实际执行的记录，和模型自己写的回答分开。
    for (const run of message.toolRuns ?? []) {
      const note = document.createElement('div');
      note.className = run.output.error ? 'tool-run error' : 'tool-run';
      note.textContent = `第 ${run.round} 轮 · ${describeToolRun(run)}`;
      body.append(note);
    }

    body.append(bubble);
    row.append(avatar, body);
    container.append(row);
  }

  if (state.busy && state.pendingChat === state.current) {
    const note = document.createElement('p');
    note.className = 'typing';
    note.textContent = '✳  正在思考，图片题可能需要几分钟…';
    container.append(note);
  }

  $('send').disabled = state.busy;
  $('chatArea').scrollTop = $('chatArea').scrollHeight;
}

async function prepareImage(file) {
  if (!file.type.startsWith('image/')) {
    throw new Error('请选择图片文件。');
  }

  if (file.size > 20 * 1024 * 1024) {
    throw new Error('图片超过 20 MB，请选择较小的图片。');
  }

  const url = URL.createObjectURL(file);
  try {
    const image = new Image();
    image.src = url;
    await image.decode();

    const scale = Math.min(1, 1600 / Math.max(image.naturalWidth, image.naturalHeight));
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.round(image.naturalWidth * scale));
    canvas.height = Math.max(1, Math.round(image.naturalHeight * scale));
    canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
    return canvas.toDataURL('image/jpeg', 0.85).split(',')[1];
  } finally {
    URL.revokeObjectURL(url);
  }
}

async function send() {
  if (state.busy) {
    return;
  }

  const text = $('prompt').value.trim();
  if (!text && !state.image) {
    return;
  }

  const chat = state.current;
  const message = {
    role: 'user',
    content: text || '请读出图片中的内容，并回答问题。',
    image: state.image,
  };
  chat.messages.push(message);
  if (chat.title === '新的对话') {
    chat.title = text ? text.slice(0, 20) : '图片问题';
  }

  state.image = null;
  $('preview').hidden = true;
  $('imageInput').value = '';
  $('prompt').value = '';
  state.busy = true;
  state.pendingChat = chat;
  render();

  try {
    const messages = chat.messages
      .filter((m) => {
        return !m.error;
      })
      .slice(-10)
      .map(({ role, content, image }) => {
        return { role, content, image };
      });

    const response = await fetch('/api/chat', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ messages }),
    });
    const data = await response.json();

    if (!response.ok) {
      throw new Error(data.detail || data.error || '请求失败，请重试。');
    }

    chat.messages.push({
      role: 'assistant',
      toolRuns: data.toolRuns,
      content: data.answer + (data.truncated ? '\n\n（回答达到长度限制，可继续追问。）' : ''),
    });
  } catch (error) {
    chat.messages.push({
      role: 'assistant',
      content: error.message || '连接失败，请检查网络。',
      error: true,
    });
  } finally {
    state.busy = false;
    state.pendingChat = null;
    render();
  }
}

$('newChat').onclick = newChat;

$('menu').onclick = () => {
  return sidebar.classList.toggle('open');
};

$('send').onclick = send;

$('prompt').addEventListener('keydown', (event) => {
  if (
    event.key === 'Enter' &&
    !event.shiftKey &&
    !event.isComposing &&
    !/Mobi|iPhone|iPad/i.test(navigator.userAgent)
  ) {
    event.preventDefault();
    send();
  }
});

$('removeImage').onclick = () => {
  state.image = null;
  $('preview').hidden = true;
  $('imageInput').value = '';
};

$('imageInput').onchange = async (event) => {
  if (!event.target.files[0]) {
    return;
  }

  try {
    state.image = await prepareImage(event.target.files[0]);
    $('previewImage').src = 'data:image/jpeg;base64,' + state.image;
    $('preview').hidden = false;
  } catch (error) {
    alert(error.message || '无法读取图片，请尝试使用 JPG 或 PNG。');
    event.target.value = '';
  }
};

document.querySelectorAll('[data-prompt]').forEach((button) => {
  button.onclick = () => {
    $('prompt').value = button.dataset.prompt;
    $('prompt').focus();
  };
});

newChat();
